using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

[InitializeOnLoad]
public static class CodexUnityBridge
{
    private const string EnabledPrefsKey = "Dragon.CodexUnityBridge.Enabled";
    private const string MenuRoot = "Tools/UI/Codex Bridge/";
    private const string BridgeRoot = @"C:\tmp\CodexUnityBridge";
    private const string RequestPath = BridgeRoot + @"\request.json";
    private const string ResultPath = BridgeRoot + @"\last_result.json";
    private const string LogPath = BridgeRoot + @"\bridge.log";

    private static double nextPollTime;

    public static bool Enabled
    {
        get { return EditorPrefs.GetBool(EnabledPrefsKey, false); }
        private set { EditorPrefs.SetBool(EnabledPrefsKey, value); }
    }

    static CodexUnityBridge()
    {
        EnsureBridgeRoot();
        EditorApplication.update += OnUpdate;

        if (Enabled)
        {
            WriteLog("Bridge loaded; polling is enabled.");
        }
    }

    [MenuItem(MenuRoot + "Enable Command Polling", false, 2301)]
    public static void EnablePolling()
    {
        Enabled = true;
        EnsureBridgeRoot();
        WriteLog("Polling enabled.");
        WriteResult(BuildOkResult(NewLocalRequest("capture_state"), "Polling enabled."));
    }

    [MenuItem(MenuRoot + "Enable Command Polling", true)]
    private static bool ValidateEnablePolling()
    {
        return !Enabled;
    }

    [MenuItem(MenuRoot + "Disable Command Polling", false, 2302)]
    public static void DisablePolling()
    {
        WriteLog("Polling disabled.");
        Enabled = false;
    }

    [MenuItem(MenuRoot + "Disable Command Polling", true)]
    private static bool ValidateDisablePolling()
    {
        return Enabled;
    }

    [MenuItem(MenuRoot + "Process Request Once", false, 2303)]
    public static void ProcessRequestOnce()
    {
        EnsureBridgeRoot();

        if (!File.Exists(RequestPath))
        {
            WriteResult(BuildOkResult(NewLocalRequest("capture_state"), "No request.json found."));
            EditorUtility.DisplayDialog("Codex Unity Bridge", "No request.json found.", "OK");
            return;
        }

        ProcessRequestFile();
    }

    [MenuItem(MenuRoot + "Run Self Test", false, 2304)]
    public static void RunSelfTest()
    {
        EnsureBridgeRoot();
        var result = ExecuteRequest(NewLocalRequest("ping"));
        WriteResult(result);
        EditorUtility.DisplayDialog("Codex Unity Bridge", result.status == "ok" ? "Self test passed." : result.message, "OK");
    }

    [MenuItem(MenuRoot + "Open Bridge Folder", false, 2305)]
    public static void OpenBridgeFolder()
    {
        EnsureBridgeRoot();
        EditorUtility.RevealInFinder(BridgeRoot);
    }

    internal static string GetStatusText()
    {
        EnsureBridgeRoot();
        return string.Format(
            "Polling: {0}\nRequest: {1}\nResult: {2}\nLog: {3}",
            Enabled ? "Enabled" : "Disabled",
            RequestPath,
            ResultPath,
            LogPath);
    }

    private static void OnUpdate()
    {
        if (!Enabled || EditorApplication.timeSinceStartup < nextPollTime)
        {
            return;
        }

        nextPollTime = EditorApplication.timeSinceStartup + 0.5d;

        if (EditorApplication.isCompiling || EditorApplication.isUpdating)
        {
            return;
        }

        if (File.Exists(RequestPath))
        {
            ProcessRequestFile();
        }
    }

    private static void ProcessRequestFile()
    {
        string raw = null;
        CodexUnityBridgeRequest request = null;

        try
        {
            raw = File.ReadAllText(RequestPath, Encoding.UTF8);
            request = JsonUtility.FromJson<CodexUnityBridgeRequest>(raw);

            if (request == null || string.IsNullOrEmpty(request.command))
            {
                throw new InvalidOperationException("request.json must contain a command field.");
            }

            var result = ExecuteRequest(request);
            WriteResult(result);
            ArchiveRequest(raw, request, result.status);
        }
        catch (Exception ex)
        {
            var failedRequest = request ?? NewLocalRequest("unknown");
            var result = BuildErrorResult(failedRequest, ex);
            WriteResult(result);
            WriteLog("Request failed: " + ex);

            if (!string.IsNullOrEmpty(raw))
            {
                ArchiveRequest(raw, failedRequest, "error");
            }
        }
    }

    private static CodexUnityBridgeResult ExecuteRequest(CodexUnityBridgeRequest request)
    {
        try
        {
            var command = request.command.Trim().ToLowerInvariant();

            if (command == "ping" || command == "capture_state")
            {
                return BuildOkResult(request, command == "ping" ? "pong" : "state captured");
            }

            if (command == "select_asset")
            {
                var obj = LoadAsset<UnityEngine.Object>(request.assetPath);
                Selection.activeObject = obj;
                EditorGUIUtility.PingObject(obj);
                return BuildOkResult(request, "Selected " + request.assetPath);
            }

            if (command == "open_asset")
            {
                var obj = LoadAsset<UnityEngine.Object>(request.assetPath);
                Selection.activeObject = obj;
                EditorGUIUtility.PingObject(obj);
                AssetDatabase.OpenAsset(obj);
                return BuildOkResult(request, "Opened " + request.assetPath);
            }

            if (command == "open_prefab")
            {
                var prefab = LoadAsset<GameObject>(request.assetPath);
                Selection.activeObject = prefab;
                EditorGUIUtility.PingObject(prefab);
                AssetDatabase.OpenAsset(prefab);
                return BuildOkResult(request, "Opened prefab " + request.assetPath);
            }

            if (command == "execute_menu")
            {
                if (string.IsNullOrEmpty(request.menuPath))
                {
                    throw new InvalidOperationException("execute_menu requires menuPath.");
                }

                if (!EditorApplication.ExecuteMenuItem(request.menuPath))
                {
                    throw new InvalidOperationException("Unity did not execute menu item: " + request.menuPath);
                }

                return BuildOkResult(request, "Executed menu item " + request.menuPath);
            }

            if (command == "save_assets")
            {
                AssetDatabase.SaveAssets();
                AssetDatabase.Refresh();
                return BuildOkResult(request, "Assets saved and refreshed.");
            }

            if (command == "open_scene")
            {
                OpenScene(request);
                return BuildOkResult(request, "Opened scene " + request.scenePath);
            }

            if (command == "dump_prefab_tree")
            {
                var outputPath = DumpPrefabTree(request);
                var result = BuildOkResult(request, "Prefab tree dumped.");
                result.outputPath = outputPath;
                return result;
            }

            throw new InvalidOperationException("Unknown command: " + request.command);
        }
        catch (Exception ex)
        {
            return BuildErrorResult(request, ex);
        }
    }

    private static void OpenScene(CodexUnityBridgeRequest request)
    {
        if (string.IsNullOrEmpty(request.scenePath))
        {
            throw new InvalidOperationException("open_scene requires scenePath.");
        }

        if (!request.force && !EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo())
        {
            throw new OperationCanceledException("Scene switch cancelled.");
        }

        EditorSceneManager.OpenScene(NormalizeAssetPath(request.scenePath), OpenSceneMode.Single);
    }

    private static string DumpPrefabTree(CodexUnityBridgeRequest request)
    {
        var assetPath = NormalizeAssetPath(request.assetPath);
        var prefab = LoadAsset<GameObject>(assetPath);
        var outputPath = string.IsNullOrEmpty(request.outputPath)
            ? Path.Combine(BridgeRoot, "prefab_tree.txt")
            : request.outputPath;

        var outputDirectory = Path.GetDirectoryName(outputPath);
        if (!string.IsNullOrEmpty(outputDirectory))
        {
            Directory.CreateDirectory(outputDirectory);
        }

        var root = PrefabUtility.LoadPrefabContents(assetPath);
        try
        {
            using (var writer = new StreamWriter(outputPath, false, Encoding.UTF8))
            {
                writer.WriteLine("Prefab: " + prefab.name);
                writer.WriteLine("Asset: " + assetPath);
                writer.WriteLine();
                WriteTransformTree(root.transform, string.Empty, writer);
            }
        }
        finally
        {
            PrefabUtility.UnloadPrefabContents(root);
        }

        return outputPath;
    }

    private static void WriteTransformTree(Transform transform, string indent, StreamWriter writer)
    {
        var go = transform.gameObject;
        var rect = go.GetComponent<RectTransform>();

        writer.Write(indent);
        writer.Write("- ");
        writer.Write(go.name);

        if (!go.activeSelf)
        {
            writer.Write(" [inactive]");
        }

        if (rect != null)
        {
            writer.Write(" rect=(");
            writer.Write(rect.anchoredPosition.x.ToString("0.###"));
            writer.Write(", ");
            writer.Write(rect.anchoredPosition.y.ToString("0.###"));
            writer.Write(") size=(");
            writer.Write(rect.sizeDelta.x.ToString("0.###"));
            writer.Write(", ");
            writer.Write(rect.sizeDelta.y.ToString("0.###"));
            writer.Write(")");
        }

        writer.Write(" components=[");
        writer.Write(string.Join(", ", GetComponentNames(go).ToArray()));
        writer.WriteLine("]");

        foreach (Transform child in transform)
        {
            WriteTransformTree(child, indent + "  ", writer);
        }
    }

    private static List<string> GetComponentNames(GameObject go)
    {
        var names = new List<string>();
        var components = go.GetComponents<Component>();

        foreach (var component in components)
        {
            names.Add(component == null ? "MissingScript" : component.GetType().Name);
        }

        return names;
    }

    private static T LoadAsset<T>(string path) where T : UnityEngine.Object
    {
        var assetPath = NormalizeAssetPath(path);
        var asset = AssetDatabase.LoadAssetAtPath<T>(assetPath);

        if (asset == null)
        {
            throw new FileNotFoundException("Unity asset not found: " + assetPath);
        }

        return asset;
    }

    private static string NormalizeAssetPath(string path)
    {
        if (string.IsNullOrEmpty(path))
        {
            throw new InvalidOperationException("Asset path cannot be empty.");
        }

        path = path.Replace('\\', '/');
        var dataPath = Application.dataPath.Replace('\\', '/');
        var projectRoot = dataPath.Substring(0, dataPath.Length - "/Assets".Length);

        if (path.StartsWith(projectRoot + "/", StringComparison.OrdinalIgnoreCase))
        {
            path = path.Substring(projectRoot.Length + 1);
        }

        if (string.Equals(path, "Assets", StringComparison.OrdinalIgnoreCase))
        {
            return "Assets";
        }

        if (!path.StartsWith("Assets/", StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException("Expected a Unity asset path under Assets/: " + path);
        }

        return path;
    }

    private static CodexUnityBridgeRequest NewLocalRequest(string command)
    {
        return new CodexUnityBridgeRequest
        {
            id = "local-" + DateTime.Now.ToString("yyyyMMdd-HHmmss"),
            command = command
        };
    }

    private static CodexUnityBridgeResult BuildOkResult(CodexUnityBridgeRequest request, string message)
    {
        var result = new CodexUnityBridgeResult
        {
            id = request.id,
            command = request.command,
            status = "ok",
            message = message,
            timestamp = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss")
        };

        FillEditorState(result);
        return result;
    }

    private static CodexUnityBridgeResult BuildErrorResult(CodexUnityBridgeRequest request, Exception ex)
    {
        var result = new CodexUnityBridgeResult
        {
            id = request.id,
            command = request.command,
            status = "error",
            message = ex.Message,
            timestamp = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"),
            stackTrace = ex.ToString()
        };

        FillEditorState(result);
        return result;
    }

    private static void FillEditorState(CodexUnityBridgeResult result)
    {
        var activeScene = SceneManager.GetActiveScene();
        result.unityVersion = Application.unityVersion;
        result.productName = PlayerSettings.productName;
        result.projectPath = Directory.GetParent(Application.dataPath).FullName;
        result.activeScene = string.IsNullOrEmpty(activeScene.path) ? activeScene.name : activeScene.path;
        result.isPlaying = EditorApplication.isPlaying;
        result.isCompiling = EditorApplication.isCompiling;

        if (Selection.activeObject != null)
        {
            result.selectionName = Selection.activeObject.name;
            result.selectionPath = AssetDatabase.GetAssetPath(Selection.activeObject);
        }
    }

    private static void WriteResult(CodexUnityBridgeResult result)
    {
        EnsureBridgeRoot();
        File.WriteAllText(ResultPath, JsonUtility.ToJson(result, true), Encoding.UTF8);
        WriteLog(result.status + " " + result.command + " " + result.message);
    }

    private static void ArchiveRequest(string raw, CodexUnityBridgeRequest request, string status)
    {
        try
        {
            var processedRoot = Path.Combine(BridgeRoot, "processed");
            Directory.CreateDirectory(processedRoot);

            var id = string.IsNullOrEmpty(request.id) ? DateTime.Now.Ticks.ToString() : request.id;
            var archiveName = SafeFileName(DateTime.Now.ToString("yyyyMMdd-HHmmss") + "-" + status + "-" + id) + ".json";
            File.WriteAllText(Path.Combine(processedRoot, archiveName), raw, Encoding.UTF8);
            File.Delete(RequestPath);
        }
        catch (Exception ex)
        {
            WriteLog("Could not archive request: " + ex.Message);
        }
    }

    private static string SafeFileName(string value)
    {
        var invalid = Path.GetInvalidFileNameChars();
        var builder = new StringBuilder(value.Length);

        foreach (var c in value)
        {
            builder.Append(Array.IndexOf(invalid, c) >= 0 ? '_' : c);
        }

        return builder.ToString();
    }

    private static void EnsureBridgeRoot()
    {
        if (!Directory.Exists(BridgeRoot))
        {
            Directory.CreateDirectory(BridgeRoot);
        }
    }

    private static void WriteLog(string message)
    {
        EnsureBridgeRoot();
        File.AppendAllText(LogPath, DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + " " + message + Environment.NewLine, Encoding.UTF8);
    }
}

public class CodexUnityBridgeWindow : EditorWindow
{
    [MenuItem("Tools/UI/Codex Bridge/Open Control Panel", false, 2300)]
    public static void Open()
    {
        var window = GetWindow<CodexUnityBridgeWindow>("Codex Bridge");
        window.minSize = new Vector2(500, 220);
        window.Show();
    }

    private void OnGUI()
    {
        EditorGUILayout.LabelField("Codex Unity Bridge", EditorStyles.boldLabel);
        EditorGUILayout.HelpBox(CodexUnityBridge.GetStatusText(), MessageType.Info);

        using (new EditorGUILayout.HorizontalScope())
        {
            if (GUILayout.Button("Enable Polling", GUILayout.Height(30)))
            {
                CodexUnityBridge.EnablePolling();
            }

            if (GUILayout.Button("Disable Polling", GUILayout.Height(30)))
            {
                CodexUnityBridge.DisablePolling();
            }
        }

        using (new EditorGUILayout.HorizontalScope())
        {
            if (GUILayout.Button("Run Self Test", GUILayout.Height(30)))
            {
                CodexUnityBridge.RunSelfTest();
            }

            if (GUILayout.Button("Process Request Once", GUILayout.Height(30)))
            {
                CodexUnityBridge.ProcessRequestOnce();
            }

            if (GUILayout.Button("Open Bridge Folder", GUILayout.Height(30)))
            {
                CodexUnityBridge.OpenBridgeFolder();
            }
        }
    }
}

[Serializable]
public class CodexUnityBridgeRequest
{
    public string id;
    public string command;
    public string assetPath;
    public string scenePath;
    public string menuPath;
    public string outputPath;
    public bool force;
}

[Serializable]
public class CodexUnityBridgeResult
{
    public string id;
    public string command;
    public string status;
    public string message;
    public string timestamp;
    public string unityVersion;
    public string productName;
    public string projectPath;
    public string activeScene;
    public string selectionName;
    public string selectionPath;
    public string outputPath;
    public string stackTrace;
    public bool isPlaying;
    public bool isCompiling;
}
