using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;

public static class FigmaBridgeJson
{
    public static string ToJson(FigmaBridgePackage package)
    {
        return JsonUtility.ToJson(package, true);
    }

    public static string ToJson(FigmaBridgeColorStylePackage package)
    {
        return JsonUtility.ToJson(package, true);
    }

    public static void WritePackage(FigmaBridgePackage package, string exportRoot)
    {
        WritePackageToFolder(package, exportRoot, true);
    }

    public static string WritePackageToFolder(FigmaBridgePackage package, string exportRoot, bool revealInFinder)
    {
        var safeName = MakeSafeFileName(package.source.prefabName);
        var targetFolder = AssetDatabase.GenerateUniqueAssetPath($"{exportRoot}/{safeName}_{package.targetKind.ToLowerInvariant()}");

        Directory.CreateDirectory(targetFolder);
        Directory.CreateDirectory($"{targetFolder}/source");
        Directory.CreateDirectory($"{targetFolder}/images");

        FigmaBridgeImageExporter.ExportImages(package, $"{targetFolder}/images");

        File.WriteAllText($"{targetFolder}/manifest.json", ToJson(package), new UTF8Encoding(false));
        File.WriteAllText($"{targetFolder}/source/source_info.txt", BuildSourceInfo(package), new UTF8Encoding(false));
        File.WriteAllText($"{targetFolder}/source/nested_prefabs.txt", BuildNestedPrefabInfo(package), new UTF8Encoding(false));

        AssetDatabase.Refresh();
        if (revealInFinder)
        {
            EditorUtility.RevealInFinder(targetFolder);
        }

        Debug.Log($"Figma Bridge export complete: {targetFolder}");
        return targetFolder;
    }

    public static void WriteColorStylePackage(FigmaBridgeColorStylePackage package, string exportRoot)
    {
        var targetFolder = AssetDatabase.GenerateUniqueAssetPath($"{exportRoot}/{FigmaBridgeColorStyleExporter.DefaultPackageName}");

        Directory.CreateDirectory(targetFolder);
        Directory.CreateDirectory($"{targetFolder}/source");

        File.WriteAllText($"{targetFolder}/manifest.json", ToJson(package), new UTF8Encoding(false));
        File.WriteAllText($"{targetFolder}/source/color_area_source.txt", BuildColorStyleSourceInfo(package), new UTF8Encoding(false));
        File.WriteAllText($"{targetFolder}/README_IMPORT_IN_FIGMA.txt", BuildColorStyleImportReadme(), new UTF8Encoding(false));

        AssetDatabase.Refresh();
        EditorUtility.RevealInFinder(targetFolder);
        Debug.Log($"Figma Bridge color style export complete: {targetFolder}");
    }

    private static string BuildColorStyleSourceInfo(FigmaBridgeColorStylePackage package)
    {
        var sb = new StringBuilder();
        sb.AppendLine($"Source: {package.source.sourcePath}");
        sb.AppendLine($"TargetKind: {package.targetKind}");
        sb.AppendLine($"StyleNamespace: {package.styleNamespace}");
        sb.AppendLine($"ColorCount: {package.styleColors.Count}");
        sb.AppendLine($"SourceHash: {package.source.sourceHash}");
        sb.AppendLine($"ExportedAt: {package.exportedAt}");
        return sb.ToString();
    }

    private static string BuildColorStyleImportReadme()
    {
        return string.Join("\n", new[]
        {
            "This folder is a Figma Bridge data package, not a Figma development plugin.",
            "",
            "Correct workflow:",
            "1. In Figma, install the plugin from:",
            "   Assets/Content/UI/Editor/FigmaBridge/FigmaPlugin/manifest.json",
            "2. Run the Unity Figma Bridge Importer plugin.",
            "3. In the plugin window, select this whole dragon_style_color folder.",
            "",
            "Do not use Figma > Plugins & widgets > Development > Import from manifest on this folder."
        });
    }

    private static string BuildSourceInfo(FigmaBridgePackage package)
    {
        var sb = new StringBuilder();
        sb.AppendLine($"UnityPrefab: {package.source.prefabPath}");
        sb.AppendLine($"PrefabGuid: {package.source.prefabGuid}");
        sb.AppendLine($"TargetKind: {package.targetKind}");
        sb.AppendLine($"SourceHash: {package.source.sourceHash}");
        sb.AppendLine($"ExportedAt: {package.exportedAt}");
        return sb.ToString();
    }

    private static string BuildNestedPrefabInfo(FigmaBridgePackage package)
    {
        var sb = new StringBuilder();
        AppendNestedPrefabInfo(package.root, sb);
        if (sb.Length == 0)
        {
            sb.AppendLine("No nested prefab references found.");
        }

        return sb.ToString();
    }

    private static void AppendNestedPrefabInfo(FigmaBridgeNode node, StringBuilder sb)
    {
        if (node == null)
        {
            return;
        }

        if (node.prefabReference != null && node.prefabReference.isPrefabInstanceRoot)
        {
            sb.AppendLine($"{node.path}");
            sb.AppendLine($"  SourcePrefab: {node.prefabReference.sourcePrefabPath}");
            sb.AppendLine($"  SourceGuid: {node.prefabReference.sourcePrefabGuid}");
            sb.AppendLine($"  LocalId: {node.prefabReference.sourceLocalId}");
        }

        foreach (var child in node.children)
        {
            AppendNestedPrefabInfo(child, sb);
        }
    }

    private static string MakeSafeFileName(string value)
    {
        if (string.IsNullOrEmpty(value))
        {
            return "figma_bridge_export";
        }

        var invalid = Path.GetInvalidFileNameChars();
        var builder = new StringBuilder(value.Length);
        foreach (var c in value)
        {
            builder.Append(System.Array.IndexOf(invalid, c) >= 0 ? '_' : c);
        }

        return builder.ToString();
    }
}
