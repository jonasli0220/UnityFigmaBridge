# Unity Figma Bridge

Unity Figma Bridge is a small Unity Editor + Figma development plugin workflow for exporting Unity UI prefabs into editable Figma components or frames.

The repository keeps the same path layout as the source Unity project so the tool can be copied back into a Unity project directly:

```text
Assets/Content/UI/Editor/CodexUnityBridge.cs
Assets/Content/UI/Editor/FigmaBridge/
Assets/Content/UI/Editor/FigmaBridge/FigmaPlugin/
```

## What Is Included

- Unity editor exporter for selected UI prefabs.
- Figma package writer and JSON model definitions.
- Image export helpers, including stretched PNG previews for sliced sprites.
- Local one-click sync server at `http://localhost:18733`.
- Figma development plugin importer, including text, RectTransform, visibility, layout metadata, image fills, and shared plugin data.
- Conservative Figma-to-Unity restore importer.
- Codex Unity Bridge for file-based editor automation.

## What Is Not Included

- Game prefab assets.
- Sprite/image source assets.
- Generated `FigmaBridgeExports` or `FigmaBridgeImports` packages.
- Unity `Library`, build output, or project cache files.

## Quick Use

1. Copy this repository's `Assets/Content/UI/Editor` folder into a Unity project with the expected UI dependencies.
2. In Unity, use `Tools/UI/Figma Bridge/Open Exporter` or the prefab context menu under `Assets/UI/Figma Bridge`.
3. In Figma Desktop, import the development plugin from `Assets/Content/UI/Editor/FigmaBridge/FigmaPlugin/manifest.json`.
4. Run `Unity Figma Bridge Importer v18734` and keep `Auto import latest Unity export` enabled for one-click component import.

For detailed behavior and implementation notes, read `Assets/Content/UI/Editor/FigmaBridge/README.md`.
