using System;
using System.IO;
using UnityEditor;
using UnityEngine;

[InitializeOnLoad]
public static class FigmaBridgeCommandRunner
{
    private const string CommandDir = "Assets/Content/UI/FigmaBridgeCommands";
    private static double nextPollTime;
    private static bool isRunning;

    static FigmaBridgeCommandRunner()
    {
        EditorApplication.update += Poll;
    }

    private static void Poll()
    {
        if (isRunning || EditorApplication.isCompiling || EditorApplication.isUpdating)
        {
            return;
        }

        if (EditorApplication.timeSinceStartup < nextPollTime)
        {
            return;
        }

        nextPollTime = EditorApplication.timeSinceStartup + 1.0d;

        if (!Directory.Exists(CommandDir))
        {
            return;
        }

        var files = Directory.GetFiles(CommandDir, "*.request.json");
        Array.Sort(files, StringComparer.Ordinal);
        if (files.Length == 0)
        {
            return;
        }

        isRunning = true;
        try
        {
            RunCommand(files[0]);
        }
        finally
        {
            isRunning = false;
        }
    }

    private static void RunCommand(string requestPath)
    {
        var responsePath = requestPath.Replace(".request.json", ".response.json");
        var processingPath = requestPath.Replace(".request.json", ".processing.json");
        try
        {
            if (File.Exists(processingPath))
            {
                File.Delete(processingPath);
            }

            File.Move(requestPath, processingPath);
            var request = JsonUtility.FromJson<FigmaBridgeCommandRequest>(File.ReadAllText(processingPath));
            if (request == null || string.IsNullOrEmpty(request.command))
            {
                throw new InvalidOperationException("Invalid Figma Bridge command request.");
            }

            var response = new FigmaBridgeCommandResponse
            {
                command = request.command,
                ok = true,
                startedAt = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss")
            };

            if (string.Equals(request.command, "export_samples", StringComparison.OrdinalIgnoreCase))
            {
                var report = FigmaBridgeSampleValidator.ExportAndValidateSamples(request.exportRoot);
                response.message = $"Exported {report.exportedPackages} sample packages.";
                response.exportedPackages = report.exportedPackages;
                response.warningCount = report.warningCount;
                response.reportPath = report.reportPath;
            }
            else if (string.Equals(request.command, "export_prefab", StringComparison.OrdinalIgnoreCase))
            {
                var prefabPath = NormalizeAssetPath(request.prefabPath);
                var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(prefabPath);
                if (prefab == null)
                {
                    throw new FileNotFoundException($"Prefab not found: {prefabPath}");
                }

                var targetKind = ParseTargetKind(request.targetKind);
                var exportRoot = !string.IsNullOrEmpty(request.exportRoot)
                    ? request.exportRoot
                    : FigmaBridgeExporter.DefaultExportRoot;
                var package = FigmaBridgeExporter.ExportPrefab(prefab, targetKind, DefaultExportOptions());
                var packagePath = FigmaBridgeJson.WritePackageToFolder(package, exportRoot, false);

                response.message = $"Exported {prefabPath} as {targetKind} to {packagePath}.";
                response.packagePath = packagePath;
                response.manifestPath = $"{packagePath}/manifest.json";
            }
            else if (string.Equals(request.command, "import_restore", StringComparison.OrdinalIgnoreCase))
            {
                var jsonPath = !string.IsNullOrEmpty(request.jsonPath) ? request.jsonPath : request.restoreJsonPath;
                var report = FigmaBridgeUnityImporter.ImportRestorePackageFromFile(jsonPath, request.importRoot);
                response.message = $"Imported restore JSON to {report.outputPrefabPath}.";
                response.reportPath = report.reportPath;
                response.outputPrefabPath = report.outputPrefabPath;
                response.updatedNodes = report.updatedNodes;
                response.missingNodes = report.missingNodes;
                response.updatedTexts = report.updatedTexts;
                response.reusedSprites = report.reusedSprites;
                response.changedImages = report.changedImages;
                response.missingSprites = report.missingSprites;
            }
            else
            {
                throw new InvalidOperationException($"Unsupported Figma Bridge command: {request.command}");
            }

            response.finishedAt = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss");
            File.WriteAllText(responsePath, JsonUtility.ToJson(response, true));
        }
        catch (Exception ex)
        {
            var response = new FigmaBridgeCommandResponse
            {
                command = Path.GetFileNameWithoutExtension(requestPath),
                ok = false,
                message = ex.ToString(),
                finishedAt = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss")
            };
            File.WriteAllText(responsePath, JsonUtility.ToJson(response, true));
            Debug.LogException(ex);
        }
        finally
        {
            if (File.Exists(processingPath))
            {
                File.Delete(processingPath);
            }

            AssetDatabase.Refresh();
        }
    }

    private static string NormalizeAssetPath(string assetPath)
    {
        if (string.IsNullOrEmpty(assetPath))
        {
            throw new InvalidOperationException("prefabPath is required.");
        }

        assetPath = assetPath.Replace('\\', '/');
        var dataPath = Application.dataPath.Replace('\\', '/');
        var projectRoot = dataPath.Substring(0, dataPath.Length - "/Assets".Length);

        if (assetPath.StartsWith(projectRoot + "/", StringComparison.OrdinalIgnoreCase))
        {
            assetPath = assetPath.Substring(projectRoot.Length + 1);
        }

        if (!assetPath.StartsWith("Assets/", StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException($"Expected prefabPath under Assets/: {assetPath}");
        }

        return assetPath;
    }

    private static FigmaBridgeTargetKind ParseTargetKind(string targetKind)
    {
        if (string.IsNullOrEmpty(targetKind))
        {
            return FigmaBridgeTargetKind.Component;
        }

        FigmaBridgeTargetKind parsed;
        if (!Enum.TryParse(targetKind, true, out parsed))
        {
            throw new InvalidOperationException($"Unsupported targetKind: {targetKind}");
        }

        return parsed;
    }

    private static FigmaBridgeExportOptions DefaultExportOptions()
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
}

[Serializable]
public class FigmaBridgeCommandRequest
{
    public string command;
    public string exportRoot;
    public string prefabPath;
    public string targetKind;
    public string jsonPath;
    public string restoreJsonPath;
    public string importRoot;
}

[Serializable]
public class FigmaBridgeCommandResponse
{
    public string command;
    public bool ok;
    public string message;
    public string startedAt;
    public string finishedAt;
    public int exportedPackages;
    public int warningCount;
    public string reportPath;
    public string packagePath;
    public string manifestPath;
    public string outputPrefabPath;
    public int updatedNodes;
    public int missingNodes;
    public int updatedTexts;
    public int reusedSprites;
    public int changedImages;
    public int missingSprites;
}
