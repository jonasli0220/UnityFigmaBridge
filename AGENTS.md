# AGENTS.md

本仓库只存放 Unity Figma Bridge 相关脚本与插件代码，用于从 Unity UI Prefab 导出可在 Figma 中导入的组件/画布。

## 协作规则

- 默认中文沟通。
- 修改前先读本文件和 `Assets/Content/UI/Editor/FigmaBridge/README.md`。
- 保持目录结构与 Unity 项目一致，方便直接拷回工程：`Assets/Content/UI/Editor/...`。
- 不提交 Unity 生成缓存、FigmaBridge 导出包、导入包、临时命令 JSON、游戏 prefab、贴图或其他项目资源。
- 需要改 Figma 导入逻辑时，优先复用 `FigmaPlugin/code.js` 的 importer，不另写简化渲染器。
- Unity Editor C# 与 Figma 插件字段必须配套修改，例如 manifest 字段、图片映射、RectTransform、layout、文本和 shared plugin data。
- local sync 当前端口为 `http://localhost:18733`，Figma plugin manifest 必须同步允许该域名。

## 主要入口

- Unity Editor bridge: `Assets/Content/UI/Editor/CodexUnityBridge.cs`
- Figma Bridge tool: `Assets/Content/UI/Editor/FigmaBridge`
- Figma plugin: `Assets/Content/UI/Editor/FigmaBridge/FigmaPlugin`
- 详细说明：`Assets/Content/UI/Editor/FigmaBridge/README.md`
