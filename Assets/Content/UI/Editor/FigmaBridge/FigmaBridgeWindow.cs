using System.IO;
using UnityEditor;
using UnityEngine;

public class FigmaBridgeWindow : EditorWindow
{
    private GameObject prefabAsset;
    private FigmaBridgeTargetKind targetKind = FigmaBridgeTargetKind.Frame;
    private bool includeInactive = true;
    private bool includeUnsupportedComponents = true;
    private bool includeScriptFields = true;
    private bool excludeEditorOnly = true;
    private bool excludeVxNodes = true;
    private bool initializeInactiveBeforeExport = true;
    private string exportRoot = FigmaBridgeExporter.DefaultExportRoot;
    private string colorStyleNamespace = FigmaBridgeColorStyleExporter.DefaultStyleNamespace;
    private string componentLibraryTargetPage = FigmaBridgeLocalSyncServer.TargetPageName;
    private Vector2 scroll;

    [MenuItem("Tools/UI/Figma Bridge/Open Exporter", false, 2000)]
    public static void Open()
    {
        var window = GetWindow<FigmaBridgeWindow>("Figma Bridge");
        window.minSize = new Vector2(460, 420);
        window.ResolveSelection();
        window.Show();
    }

    [MenuItem("Tools/UI/Figma Bridge/Export Dragon Color Styles", false, 2001)]
    private static void ExportDragonColorStylesFromMenu()
    {
        ExportDragonColorStyles(FigmaBridgeExporter.DefaultExportRoot, FigmaBridgeColorStyleExporter.DefaultStyleNamespace);
    }

    [MenuItem("Assets/UI/Figma Bridge/Export Selected Prefab to Figma Component Library", false, 2099)]
    private static void ExportSelectedPrefabToFigmaComponentLibraryFromProject()
    {
        var prefab = Selection.activeObject as GameObject;
        if (prefab == null)
        {
            return;
        }

        ExportSelectedPrefabToFigmaComponentLibrary(prefab);
    }

    [MenuItem("Assets/UI/Figma Bridge/Export Selected Prefab to Figma Component Library", true)]
    private static bool ValidateExportSelectedPrefabToFigmaComponentLibraryFromProject()
    {
        return IsPrefabAsset(Selection.activeObject as GameObject);
    }

    [MenuItem("Assets/UI/Figma Bridge/Export Selected Prefab as Frame", false, 2100)]
    private static void ExportSelectedPrefabAsFrameFromProject()
    {
        var prefab = Selection.activeObject as GameObject;
        if (prefab == null)
        {
            return;
        }

        Export(prefab, FigmaBridgeTargetKind.Frame, DefaultOptions(), FigmaBridgeExporter.DefaultExportRoot);
    }

    [MenuItem("Assets/UI/Figma Bridge/Export Selected Prefab as Frame", true)]
    private static bool ValidateExportSelectedPrefabAsFrameFromProject()
    {
        return IsPrefabAsset(Selection.activeObject as GameObject);
    }

    [MenuItem("Assets/UI/Figma Bridge/Export Selected Prefab as Component", false, 2101)]
    private static void ExportSelectedPrefabAsComponentFromProject()
    {
        var prefab = Selection.activeObject as GameObject;
        if (prefab == null)
        {
            return;
        }

        Export(prefab, FigmaBridgeTargetKind.Component, DefaultOptions(), FigmaBridgeExporter.DefaultExportRoot);
    }

    [MenuItem("Assets/UI/Figma Bridge/Export Selected Prefab as Component", true)]
    private static bool ValidateExportSelectedPrefabAsComponentFromProject()
    {
        return IsPrefabAsset(Selection.activeObject as GameObject);
    }

    private void OnSelectionChange()
    {
        ResolveSelection();
        Repaint();
    }

    private void OnGUI()
    {
        scroll = EditorGUILayout.BeginScrollView(scroll);

        EditorGUILayout.LabelField("Figma Bridge Exporter", EditorStyles.boldLabel);
        EditorGUILayout.HelpBox("Exports the selected Unity prefab as a Figma Bridge package with editable UI data, image previews, RectTransform metadata, and Unity source references for the local Figma import plugin.", MessageType.Info);

        EditorGUILayout.Space();
        using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
        {
            EditorGUILayout.LabelField("Source", EditorStyles.boldLabel);
            prefabAsset = (GameObject)EditorGUILayout.ObjectField("Prefab", prefabAsset, typeof(GameObject), false);
            if (prefabAsset != null && !IsPrefabAsset(prefabAsset))
            {
                EditorGUILayout.HelpBox("Please select a prefab asset from the Project window.", MessageType.Warning);
            }

            if (prefabAsset != null)
            {
                EditorGUILayout.LabelField("Asset Path", AssetDatabase.GetAssetPath(prefabAsset));
                EditorGUILayout.LabelField("Prefab Name", prefabAsset.name);
            }
        }

        EditorGUILayout.Space();
        using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
        {
            EditorGUILayout.LabelField("Export", EditorStyles.boldLabel);
            targetKind = (FigmaBridgeTargetKind)EditorGUILayout.EnumPopup("Figma Target", targetKind);
            exportRoot = EditorGUILayout.TextField("Export Root", exportRoot);
            EditorGUI.BeginChangeCheck();
            componentLibraryTargetPage = EditorGUILayout.TextField("Component Library Page", componentLibraryTargetPage);
            if (EditorGUI.EndChangeCheck())
            {
                FigmaBridgeLocalSyncServer.TargetPageName = componentLibraryTargetPage;
            }

            includeInactive = EditorGUILayout.ToggleLeft("Include inactive nodes", includeInactive);
            initializeInactiveBeforeExport = EditorGUILayout.ToggleLeft("Initialize inactive nodes before export", initializeInactiveBeforeExport);
            excludeEditorOnly = EditorGUILayout.ToggleLeft("Exclude EditorOnly tagged nodes", excludeEditorOnly);
            excludeVxNodes = EditorGUILayout.ToggleLeft("Exclude nodes starting with vx_", excludeVxNodes);
            includeUnsupportedComponents = EditorGUILayout.ToggleLeft("Include unsupported component refs", includeUnsupportedComponents);
            includeScriptFields = EditorGUILayout.ToggleLeft("Include script refs", includeScriptFields);
        }

        EditorGUILayout.Space();
        using (new EditorGUI.DisabledScope(!CanExport()))
        {
            if (GUILayout.Button("Export to Figma Package", GUILayout.Height(36)))
            {
                Export(prefabAsset, targetKind, BuildOptions(), exportRoot);
            }

            if (GUILayout.Button("Export Component to Figma Component Library", GUILayout.Height(30)))
            {
                ExportSelectedPrefabToFigmaComponentLibrary(prefabAsset);
            }
        }

        EditorGUILayout.Space();
        using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
        {
            EditorGUILayout.LabelField("Dragon Style Color", EditorStyles.boldLabel);
            colorStyleNamespace = EditorGUILayout.TextField("Figma Style Folder", colorStyleNamespace);
            EditorGUILayout.HelpBox("Reads game/cross/sgr_data/AB/ColorAreaData.py and exports local Figma Paint Styles under the chosen folder.", MessageType.None);
            if (GUILayout.Button("Export Dragon Color Styles", GUILayout.Height(30)))
            {
                ExportDragonColorStyles(exportRoot, colorStyleNamespace);
            }
        }

        EditorGUILayout.Space();
        EditorGUILayout.HelpBox("Output: manifest.json + source/source_info.txt + source/nested_prefabs.txt + images/. Color style export outputs manifest.json + source/color_area_source.txt. Import either package with the local FigmaPlugin/manifest.json development plugin.", MessageType.None);

        EditorGUILayout.EndScrollView();
    }

    private void ResolveSelection()
    {
        var selected = Selection.activeObject as GameObject;
        if (IsPrefabAsset(selected))
        {
            prefabAsset = selected;
        }
    }

    private bool CanExport()
    {
        return IsPrefabAsset(prefabAsset) && !string.IsNullOrEmpty(exportRoot);
    }

    private FigmaBridgeExportOptions BuildOptions()
    {
        return new FigmaBridgeExportOptions
        {
            includeInactive = includeInactive,
            includeUnsupportedComponents = includeUnsupportedComponents,
            includeScriptFields = includeScriptFields,
            excludeEditorOnly = excludeEditorOnly,
            excludeVxNodes = excludeVxNodes,
            initializeInactiveBeforeExport = initializeInactiveBeforeExport
        };
    }

    private static FigmaBridgeExportOptions DefaultOptions()
    {
        return new FigmaBridgeExportOptions
        {
            includeInactive = true,
            includeUnsupportedComponents = true,
            includeScriptFields = true,
            excludeEditorOnly = true,
            excludeVxNodes = true,
            initializeInactiveBeforeExport = true
        };
    }

    private static void Export(GameObject prefab, FigmaBridgeTargetKind kind, FigmaBridgeExportOptions options, string root)
    {
        if (!IsPrefabAsset(prefab))
        {
            EditorUtility.DisplayDialog("Figma Bridge", "Please select a prefab asset.", "OK");
            return;
        }

        if (string.IsNullOrEmpty(root))
        {
            EditorUtility.DisplayDialog("Figma Bridge", "Export root cannot be empty.", "OK");
            return;
        }

        if (!Directory.Exists(root))
        {
            Directory.CreateDirectory(root);
        }

        try
        {
            var package = FigmaBridgeExporter.ExportPrefab(prefab, kind, options);
            FigmaBridgeJson.WritePackage(package, root);
            EditorUtility.DisplayDialog("Figma Bridge", $"Exported {prefab.name} as {kind}.", "OK");
        }
        catch (System.Exception ex)
        {
            Debug.LogException(ex);
            EditorUtility.DisplayDialog("Figma Bridge Export Failed", ex.Message, "OK");
        }
    }

    private static void ExportSelectedPrefabToFigmaComponentLibrary(GameObject prefab)
    {
        if (!IsPrefabAsset(prefab))
        {
            EditorUtility.DisplayDialog("Figma Bridge", "Please select a prefab asset.", "OK");
            return;
        }

        var root = FigmaBridgeExporter.DefaultExportRoot;
        if (!Directory.Exists(root))
        {
            Directory.CreateDirectory(root);
        }

        try
        {
            var package = FigmaBridgeExporter.ExportPrefab(prefab, FigmaBridgeTargetKind.Component, DefaultOptions());
            var packagePath = FigmaBridgeJson.WritePackageToFolder(package, root, false);
            var manifestPath = $"{packagePath}/manifest.json";
            var serverRunning = FigmaBridgeLocalSyncServer.PublishPackage(
                packagePath,
                manifestPath,
                package,
                FigmaBridgeLocalSyncServer.TargetPageName);

            if (serverRunning)
            {
                Debug.Log($"Figma Bridge component queued for one-click import: {prefab.name}. Keep the Figma plugin open with auto import enabled.");
            }
            else
            {
                EditorUtility.DisplayDialog(
                    "Figma Bridge Local Sync",
                    $"Exported {prefab.name}, but the local sync server could not start on {FigmaBridgeLocalSyncServer.Url}. You can still import the package folder manually.",
                    "OK");
            }
        }
        catch (System.Exception ex)
        {
            Debug.LogException(ex);
            EditorUtility.DisplayDialog("Figma Bridge Component Library Export Failed", ex.Message, "OK");
        }
    }

    private static void ExportDragonColorStyles(string root, string styleNamespace)
    {
        if (string.IsNullOrEmpty(root))
        {
            EditorUtility.DisplayDialog("Figma Bridge", "Export root cannot be empty.", "OK");
            return;
        }

        if (!Directory.Exists(root))
        {
            Directory.CreateDirectory(root);
        }

        try
        {
            var package = FigmaBridgeColorStyleExporter.ExportDragonColorStyles(styleNamespace);
            FigmaBridgeJson.WriteColorStylePackage(package, root);
            EditorUtility.DisplayDialog("Figma Bridge", $"Exported {package.styleColors.Count} Dragon color styles.", "OK");
        }
        catch (System.Exception ex)
        {
            Debug.LogException(ex);
            EditorUtility.DisplayDialog("Figma Bridge Color Style Export Failed", ex.Message, "OK");
        }
    }

    private static bool IsPrefabAsset(GameObject candidate)
    {
        if (candidate == null)
        {
            return false;
        }

        var path = AssetDatabase.GetAssetPath(candidate);
        return !string.IsNullOrEmpty(path) &&
               path.EndsWith(".prefab", System.StringComparison.OrdinalIgnoreCase) &&
               PrefabUtility.GetPrefabAssetType(candidate) != PrefabAssetType.NotAPrefab;
    }
}
