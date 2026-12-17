use serde_json::{Value, json};
use std::{
    collections::HashMap,
    io::{BufRead, BufReader, Read, Write},
    process::{Command, Stdio},
    sync::{
        Arc, Mutex, OnceLock,
        atomic::{AtomicBool, Ordering},
        mpsc,
    },
    time::{Duration, Instant},
};
use wonderland_plugin_sdk::{HostClient, PluginError, serve};

static CANCEL: OnceLock<Mutex<HashMap<String, Arc<AtomicBool>>>> = OnceLock::new();
struct RequestGuard(String);
impl Drop for RequestGuard {
    fn drop(&mut self) {
        if let Some(map) = CANCEL.get()
            && let Ok(mut map) = map.lock()
        {
            map.remove(&self.0);
        }
    }
}
fn dispatch(
    host: HostClient,
    method: String,
    mut params: Value,
    request_id: Option<String>,
) -> Result<Value, PluginError> {
    if method == "__cancel" {
        if let Some(id) = params["requestId"].as_str()
            && let Some(map) = CANCEL.get()
            && let Ok(map) = map.lock()
            && let Some(flag) = map.get(id)
        {
            flag.store(true, Ordering::Release);
        }
        return Ok(Value::Null);
    }
    if method == "pick_path" {
        let directory = params["kind"].as_str() == Some("directory");
        let picked = host.pick_paths(directory, if directory { &[] } else { &["gil"] })?;
        return Ok(json!({"cancelled": picked.cancelled, "paths": picked.paths}));
    }
    const ALLOWED: &[&str] = &[
        "editor.invoke",
        "environment.get",
        "environment.setup",
        "workspace.create",
        "workspace.list",
        "workspace.export",
        "editor.transaction",
        "session.list",
        "session.open",
        "session.attach",
        "session.close",
        "online.start",
        "graph.list",
        "graph.get",
        "signal.list",
        "signal.references",
        "resource.list",
        "resource.references",
        "validation.run",
        "backup.list",
        "backup.create",
        "backup.restore",
        "diagnostics.logs",
        "assets.search",
        "assets.audit",
        "data.status",
        "data.check_version",
        "audio.bindings",
        "visual.bindings",
        "data.sources",
        "sources.search",
        "data.compare",
        "node.definition",
    ];
    if !ALLOWED.contains(&method.as_str()) {
        return Err(PluginError::new("METHOD_NOT_FOUND", "不支持的操作"));
    }
    // Compact desktop resource lists without changing the legacy Bridge or MCP response.
    if method == "resource.list"
        && let Some(object) = params.as_object_mut()
    {
        object.insert("compact".into(), Value::Bool(true));
    }
    let id = request_id.unwrap_or_default();
    let cancelled = Arc::new(AtomicBool::new(false));
    if !id.is_empty() {
        CANCEL
            .get_or_init(Default::default)
            .lock()
            .map_err(|_| PluginError::new("INTERNAL", "请求状态不可用"))?
            .insert(id.clone(), cancelled.clone());
    }
    let _request = RequestGuard(id);
    let _activity = host.begin_activity(&format!("千星沙箱：{method}"))?;
    let exe = std::env::current_exe()
        .map_err(|e| PluginError::new("BRIDGE_UNAVAILABLE", e.to_string()))?;
    let bridge = exe
        .parent()
        .ok_or_else(|| PluginError::new("BRIDGE_UNAVAILABLE", "无法定位桥接程序"))?
        .join("runtime")
        .join("Miliastra.Bridge.exe");
    let home = std::env::var_os("WONDERLAND_PLUGIN_DATA_DIR")
        .ok_or_else(|| PluginError::new("DATA_UNAVAILABLE", "插件数据目录不可用"))?;
    let mut command = Command::new(bridge);
    command
        .arg("--call")
        .env("WLA_SANDBOX_HOME", home)
        .stdin(Stdio::piped())
        .stdout(Stdio::piped())
        .stderr(Stdio::null());
    #[cfg(windows)]
    {
        use std::os::windows::process::CommandExt;
        command.creation_flags(0x08000000);
    }
    let mut child = command
        .spawn()
        .map_err(|e| PluginError::new("BRIDGE_UNAVAILABLE", e.to_string()))?;
    let bytes = serde_json::to_vec(&json!({"method":method,"params":params}))
        .map_err(|e| PluginError::new("INVALID_INPUT", e.to_string()))?;
    let mut input = child
        .stdin
        .take()
        .ok_or_else(|| PluginError::new("BRIDGE_UNAVAILABLE", "桥接输入不可用"))?;
    input
        .write_all(&bytes)
        .and_then(|_| input.write_all(b"\n"))
        .map_err(|e| PluginError::new("BRIDGE_UNAVAILABLE", e.to_string()))?;
    drop(input);
    let stdout = child
        .stdout
        .take()
        .ok_or_else(|| PluginError::new("PLUGIN_BRIDGE_UNAVAILABLE", "桥接输出不可用"))?;
    let (sender, receiver) = mpsc::channel();
    std::thread::spawn(move || {
        let mut line = String::new();
        let result = BufReader::new(stdout.take(32 * 1024 * 1024)).read_line(&mut line);
        let _ = sender.send(result.map(|_| line));
    });
    let deadline = Instant::now()
        + Duration::from_secs(if method == "environment.setup" {
            900
        } else {
            180
        });
    let line = loop {
        if cancelled.load(Ordering::Acquire) || Instant::now() >= deadline {
            let _ = child.kill();
            let _ = child.wait();
            return Err(PluginError::new(
                "PLUGIN_INTERRUPTED",
                "桥接调用已中断；后台操作可能仍在完成，请刷新状态后再试。",
            ));
        }
        match receiver.recv_timeout(Duration::from_millis(100)) {
            Ok(Ok(line)) => break line,
            Ok(Err(error)) => {
                let _ = child.kill();
                let _ = child.wait();
                return Err(PluginError::new("PLUGIN_BRIDGE_FAILED", error.to_string()));
            }
            Err(mpsc::RecvTimeoutError::Timeout) => {}
            Err(_) => {
                let _ = child.kill();
                let _ = child.wait();
                return Err(PluginError::new("PLUGIN_BRIDGE_FAILED", "桥接输出不可用"));
            }
        }
    };
    let wait_deadline = Instant::now() + Duration::from_secs(5);
    loop {
        match child.try_wait() {
            Ok(Some(_)) => break,
            Ok(None) if Instant::now() < wait_deadline => {
                std::thread::sleep(Duration::from_millis(20))
            }
            _ => {
                let _ = child.kill();
                let _ = child.wait();
                break;
            }
        }
    }
    let reply: Value = serde_json::from_str(&line)
        .map_err(|e| PluginError::new("PLUGIN_BRIDGE_INVALID_REPLY", e.to_string()))?;
    match reply["status"].as_str() {
        Some("ok") => Ok(reply),
        Some("error") => Err(PluginError::new(
            reply["error"]["code"].as_str().unwrap_or("BRIDGE_ERROR"),
            reply["error"]["message"].as_str().unwrap_or("操作失败"),
        )),
        _ => Err(PluginError::new(
            "BRIDGE_INVALID_REPLY",
            "桥接程序返回了无效结果",
        )),
    }
}
fn main() {
    if let Err(error) = serve(
        "wla_miliastra_sandbox",
        env!("CARGO_PKG_VERSION"),
        include_str!("../package/contract.json"),
        dispatch,
    ) {
        eprintln!("{error}");
        std::process::exit(1);
    }
}
