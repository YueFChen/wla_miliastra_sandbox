export const names: Record<string, string> = {
  sfx: "音效",
  music: "音乐",
  image: "图片",
  ui_effect: "UI 特效",
  icon: "原生图标",
  effect: "原生特效",
  object: "对象",
  node_definition: "节点定义",
  matched: "已匹配",
  missingLocal: "缺少本地",
  localOnly: "仅本地",
  nameChanged: "名称变化",
};
export const name = (s: string) => names[s] || s;

export const previewName = (s: string) =>
  ({
    noFile: "索引未声明预览",
    notChecked: "索引声明预览，未校验",
    verified: "哈希已校验",
    missingFile: "文件缺失",
    hashMismatch: "哈希不符",
    unverifiable: "无法校验",
  })[s] || s;
export const sourceName = (s: string) =>
  ({ Native: "版本数据", Local: "本地索引" })[s] || s;
export const directionName = (s: string) =>
  ({
    executionInput: "执行输入",
    executionOutput: "执行输出",
    dataInput: "数据输入",
    dataOutput: "数据输出",
  })[s] || s;
export const typeName = (s: string) =>
  ({
    entity: "实体",
    guid: "GUID",
    int: "整数",
    bool: "布尔",
    float: "浮点数",
    string: "字符串",
    guidList: "GUID 列表",
    intList: "整数列表",
    boolList: "布尔列表",
    floatList: "浮点数列表",
    stringList: "字符串列表",
    vector3: "三维向量",
    entityList: "实体列表",
    vector3List: "三维向量列表",
    config: "配置",
    prefab: "预设",
    configList: "配置列表",
    prefabList: "预设列表",
  })[s] || s;
export const categoryName = (s: string) =>
  ({
    name: "名称",
    graphFamily: "图族",
    pinAdded: "新增引脚",
    pinRemoved: "移除引脚",
    pinType: "引脚类型",
    metadata: "元数据",
    incomplete: "资料不完整",
    pinEncoding: "引脚编码",
    pinIncomplete: "引脚资料不完整",
    graphFamilyUnverified: "图族待核实",
    unclassifiedFields: "未分类字段",
  })[s] || s;
