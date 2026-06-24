using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;

public static class FigmaBridgeSampleValidator
{
    private const string CommonPrefabDir = "Assets/Content/UI/Prefab/common";
    private const string PlantPrefabDir = "Assets/Content/UI/Prefab/plant";
    private const string SampleExportRoot = "Assets/Content/UI/FigmaBridgeExports/_samples";

    [MenuItem("Tools/UI/Figma Bridge/Samples/Export Common And Plant Samples", false, 2003)]
    public static void ExportCommonAndPlantSamplesFromMenu()
    {
        if (!EditorUtility.DisplayDialog(
                "Figma Bridge Samples",
                "Export all top-level prefabs in UI/Prefab/common as Component and UI/Prefab/plant as Frame, then write a validation report?",
                "Export",
                "Cancel"))
        {
            return;
        }

        try
        {
            var report = ExportAndValidateSamples(SampleExportRoot);
            EditorUtility.DisplayDialog(
                "Figma Bridge Samples",
                $"Exported {report.exportedPackages} packages.\nWarnings: {report.warningCount}\nReport: {report.reportPath}",
                "OK");
        }
        catch (Exception ex)
        {
            Debug.LogException(ex);
            EditorUtility.DisplayDialog("Figma Bridge Sample Export Failed", ex.Message, "OK");
        }
    }

    public static FigmaBridgeSampleValidationReport ExportAndValidateSamples(string exportRoot)
    {
        exportRoot = string.IsNullOrEmpty(exportRoot) ? SampleExportRoot : exportRoot;
        if (!Directory.Exists(exportRoot))
        {
            Directory.CreateDirectory(exportRoot);
        }

        var report = new FigmaBridgeSampleValidationReport();
        ExportDirectory(CommonPrefabDir, FigmaBridgeTargetKind.Component, exportRoot, report);
        ExportDirectory(PlantPrefabDir, FigmaBridgeTargetKind.Frame, exportRoot, report);

        report.reportPath = AssetDatabase.GenerateUniqueAssetPath($"{exportRoot}/sample_validation_report.txt");
        File.WriteAllLines(report.reportPath, report.lines);
        AssetDatabase.Refresh();
        return report;
    }

    private static void ExportDirectory(string prefabDir, FigmaBridgeTargetKind targetKind, string exportRoot, FigmaBridgeSampleValidationReport report)
    {
        var guids = AssetDatabase.FindAssets("t:Prefab", new[] { prefabDir });
        Array.Sort(guids, StringComparer.Ordinal);
        foreach (var guid in guids)
        {
            var path = AssetDatabase.GUIDToAssetPath(guid);
            if (Path.GetDirectoryName(path)?.Replace("\\", "/") != prefabDir)
            {
                continue;
            }

            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(path);
            if (prefab == null)
            {
                continue;
            }

            var package = FigmaBridgeExporter.ExportPrefab(prefab, targetKind, DefaultOptions());
            FigmaBridgeJson.WritePackage(package, exportRoot);
            report.exportedPackages++;
            ValidatePackage(package, report);
        }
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

    private static void ValidatePackage(FigmaBridgePackage package, FigmaBridgeSampleValidationReport report)
    {
        var stats = new FigmaBridgeSamplePackageStats();
        Walk(package.root, stats);
        report.lines.Add($"{package.source.prefabPath} [{package.targetKind}] nodes={stats.nodes}, graphics={stats.graphics}, sprites={stats.sprites}, texts={stats.texts}, nestedPrefabs={stats.nestedPrefabs}, missingSpriteSource={stats.missingSpriteSource}");
        if (stats.missingSpriteSource > 0)
        {
            report.warningCount++;
            report.lines.Add($"  WARN missing sprite source metadata: {stats.missingSpriteSource}");
        }
    }

    private static void Walk(FigmaBridgeNode node, FigmaBridgeSamplePackageStats stats)
    {
        if (node == null)
        {
            return;
        }

        stats.nodes++;
        if (node.prefabReference != null && node.prefabReference.isPrefabInstanceRoot)
        {
            stats.nestedPrefabs++;
        }

        if (node.texts != null)
        {
            stats.texts += node.texts.Count;
        }

        if (node.graphics != null)
        {
            foreach (var graphic in node.graphics)
            {
                stats.graphics++;
                if (graphic.sprite == null)
                {
                    continue;
                }

                stats.sprites++;
                if (string.IsNullOrEmpty(graphic.sprite.assetPath) ||
                    string.IsNullOrEmpty(graphic.sprite.guid) ||
                    graphic.sprite.localId == 0)
                {
                    stats.missingSpriteSource++;
                }
            }
        }

        if (node.children == null)
        {
            return;
        }

        foreach (var child in node.children)
        {
            Walk(child, stats);
        }
    }
}

public class FigmaBridgeSampleValidationReport
{
    public int exportedPackages;
    public int warningCount;
    public string reportPath;
    public List<string> lines = new List<string>();
}

public class FigmaBridgeSamplePackageStats
{
    public int nodes;
    public int graphics;
    public int sprites;
    public int texts;
    public int nestedPrefabs;
    public int missingSpriteSource;
}
