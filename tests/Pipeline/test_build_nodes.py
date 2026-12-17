import importlib.util
import json
import subprocess
import sys
import tempfile
import unittest
from pathlib import Path

ROOT = Path(__file__).resolve().parents[2]
sys.path.insert(0, str(ROOT / 'tools' / 'Data' / 'inputs'))
from archive import number, message
spec = importlib.util.spec_from_file_location('build_nodes', ROOT / 'tools' / 'Data' / 'inputs' / 'BuildNodes.py')
build_nodes = importlib.util.module_from_spec(spec)
spec.loader.exec_module(build_nodes)

def encode(body):
    return bytes(x ^ 0xe5 for x in body)

class BuildNodesTests(unittest.TestCase):
    def test_source_and_safe_output(self):
        with tempfile.TemporaryDirectory() as temp:
            base = Path(temp)
            root = base / 'game/BeyondAssets/BeyondAssistEditor/Resource/Json'
            nodes, texts = root / 'Beyond/Node', root / 'TextMap/CHS'
            nodes.mkdir(parents=True)
            texts.mkdir(parents=True)
            key = number(1, 10001) + number(2, 20000) + number(3, 22000) + number(5, 337)
            body = message(4, message(1, key) + message(2, key)) + number(206, 441250)
            (nodes / 'node.mihoyobin').write_bytes(encode(body))
            (texts / 'text.mihoyobin').write_bytes(encode(message(2, number(2, 441250) + message(3, '测试'.encode()))))
            actual = build_nodes.build(root)
            self.assertEqual(actual['337']['text'], [[206, 441250, '测试']])
            self.assertEqual(actual['337']['nativeKeys'], [key.hex()])
            out = base / 'out.json'
            command = [sys.executable, str(ROOT / 'tools/Data/inputs/BuildNodes.py'), '--editor-json', str(root), '--output']
            subprocess.run(command + [str(out)], check=True, capture_output=True)
            self.assertEqual(json.loads(out.read_text(encoding='utf-8')), actual)
            self.assertNotEqual(subprocess.run(command + [str(out)], capture_output=True).returncode, 0)
            self.assertNotEqual(subprocess.run(command + [str(base / 'game/out.json')], capture_output=True).returncode, 0)
            self.assertEqual((nodes / 'node.mihoyobin').read_bytes(), encode(body))

if __name__ == '__main__':
    unittest.main()
