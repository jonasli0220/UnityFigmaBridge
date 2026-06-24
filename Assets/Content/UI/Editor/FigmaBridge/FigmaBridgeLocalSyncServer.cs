using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using UnityEditor;
using UnityEngine;

[InitializeOnLoad]
public static class FigmaBridgeLocalSyncServer
{
    public const int Port = 18733;
    public const string Url = "http://localhost:18733";
    public const string DefaultTargetPageName = "unity\u7EC4\u4EF6\u5E93";

    private const string TargetPageEditorPrefKey = "Dragon.FigmaBridge.ComponentLibraryTargetPage";
    private const string ServerVersion = "0.1.0";
    private const string PersistRoot = @"C:\tmp\FigmaBridgeLocalSync";
    private const string PersistFile = PersistRoot + @"\latest.json";
    private static readonly object SyncRoot = new object();
    private static readonly List<TcpListener> Listeners = new List<TcpListener>();
    private static readonly List<Thread> ListenerThreads = new List<Thread>();
    private static bool running;
    private static FigmaBridgeLocalSyncPackage latestPackage;

    static FigmaBridgeLocalSyncServer()
    {
        LoadLatestPackage();
        Start();
        AssemblyReloadEvents.beforeAssemblyReload += Stop;
        EditorApplication.quitting += Stop;
    }

    public static string TargetPageName
    {
        get
        {
            var value = EditorPrefs.GetString(TargetPageEditorPrefKey, DefaultTargetPageName);
            return string.IsNullOrWhiteSpace(value) ? DefaultTargetPageName : value.Trim();
        }
        set
        {
            EditorPrefs.SetString(TargetPageEditorPrefKey, string.IsNullOrWhiteSpace(value) ? DefaultTargetPageName : value.Trim());
        }
    }

    public static bool IsRunning
    {
        get
        {
            lock (SyncRoot)
            {
                return running;
            }
        }
    }

    public static bool PublishPackage(string packagePath, string manifestPath, FigmaBridgePackage package, string targetPageName)
    {
        if (string.IsNullOrEmpty(packagePath))
        {
            throw new ArgumentException("Package path cannot be empty.", nameof(packagePath));
        }

        if (string.IsNullOrEmpty(manifestPath))
        {
            throw new ArgumentException("Manifest path cannot be empty.", nameof(manifestPath));
        }

        var isServerRunning = Start();
        lock (SyncRoot)
        {
            latestPackage = new FigmaBridgeLocalSyncPackage
            {
                packageId = $"{DateTime.UtcNow:yyyyMMddHHmmssfff}-{Guid.NewGuid():N}",
                packagePath = NormalizePath(Path.GetFullPath(packagePath)),
                manifestPath = NormalizePath(Path.GetFullPath(manifestPath)),
                targetPageName = string.IsNullOrWhiteSpace(targetPageName) ? DefaultTargetPageName : targetPageName.Trim(),
                targetKind = package != null ? package.targetKind : string.Empty,
                prefabPath = package != null && package.source != null ? package.source.prefabPath : string.Empty,
                prefabName = package != null && package.source != null ? package.source.prefabName : string.Empty,
                exportedAt = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"),
                acknowledged = false
            };
            SaveLatestPackage();
        }

        Debug.Log($"Figma Bridge queued package for local sync: {packagePath}. Figma plugin URL: {Url}");
        return isServerRunning;
    }

    public static bool Start()
    {
        lock (SyncRoot)
        {
            if (running)
            {
                return true;
            }

            try
            {
                running = true;
                var started = StartListener(IPAddress.Loopback);
                started = StartListener(IPAddress.IPv6Loopback) || started;
                if (!started)
                {
                    running = false;
                    return false;
                }

                Debug.Log($"Figma Bridge local sync server started: {Url}");
                return true;
            }
            catch (Exception ex)
            {
                running = false;
                StopListeners();
                Debug.LogWarning($"Figma Bridge local sync server failed to start on {Url}: {ex.Message}");
                return false;
            }
        }
    }

    public static void Stop()
    {
        lock (SyncRoot)
        {
            running = false;
            StopListeners();
        }
    }

    private static bool StartListener(IPAddress address)
    {
        try
        {
            var tcpListener = new TcpListener(address, Port);
            if (address.AddressFamily == AddressFamily.InterNetworkV6)
            {
                tcpListener.Server.SetSocketOption(SocketOptionLevel.IPv6, SocketOptionName.IPv6Only, true);
            }
            tcpListener.Start();
            Listeners.Add(tcpListener);
            var thread = new Thread(ListenLoop)
            {
                IsBackground = true,
                Name = $"FigmaBridgeLocalSyncServer-{address}"
            };
            ListenerThreads.Add(thread);
            thread.Start(tcpListener);
            return true;
        }
        catch (Exception ex)
        {
            Debug.LogWarning($"Figma Bridge local sync could not listen on {address}:{Port}: {ex.Message}");
            return false;
        }
    }

    private static void StopListeners()
    {
        foreach (var tcpListener in Listeners)
        {
            try
            {
                tcpListener.Stop();
            }
            catch
            {
                // Ignore shutdown races.
            }
        }

        Listeners.Clear();
        ListenerThreads.Clear();
    }

    private static void ListenLoop(object state)
    {
        var activeListener = state as TcpListener;
        if (activeListener == null)
        {
            return;
        }

        while (IsRunning)
        {
            TcpClient client = null;
            try
            {
                client = activeListener.AcceptTcpClient();
                var clientThread = new Thread(() => HandleClient(client))
                {
                    IsBackground = true,
                    Name = "FigmaBridgeLocalSyncServer-Client"
                };
                clientThread.Start();
            }
            catch
            {
                if (client != null)
                {
                    client.Close();
                }
            }
        }
    }

    private static void HandleClient(TcpClient client)
    {
        using (client)
        {
            try
            {
                client.NoDelay = true;
                client.ReceiveTimeout = 3000;
                client.SendTimeout = 3000;
                var stream = client.GetStream();
                var requestText = ReadHttpHeader(stream);
                var requestLine = GetRequestLine(requestText);
                if (string.IsNullOrEmpty(requestLine))
                {
                    WriteJson(stream, 400, "{\"ok\":false,\"message\":\"empty request\"}");
                    return;
                }

                var parts = requestLine.Split(' ');
                var method = parts.Length > 0 ? parts[0].ToUpperInvariant() : string.Empty;
                var path = parts.Length > 1 ? parts[1] : "/";

                if (method == "OPTIONS")
                {
                    WriteJson(stream, 204, string.Empty);
                    return;
                }

                if (path.StartsWith("/latest", StringComparison.OrdinalIgnoreCase))
                {
                    WriteJson(stream, 200, BuildLatestResponse());
                    return;
                }

                if (path.StartsWith("/ack", StringComparison.OrdinalIgnoreCase))
                {
                    Acknowledge(ParseQueryValue(path, "id"));
                    WriteJson(stream, 200, "{\"ok\":true}");
                    return;
                }

                if (path.StartsWith("/status", StringComparison.OrdinalIgnoreCase))
                {
                    WriteJson(stream, 200, BuildStatusResponse());
                    return;
                }

                WriteJson(stream, 404, "{\"ok\":false,\"message\":\"not found\"}");
            }
            catch (Exception ex)
            {
                try
                {
                    WriteJson(client.GetStream(), 500, "{\"ok\":false,\"message\":\"" + JsonEscape(ex.Message) + "\"}");
                }
                catch
                {
                    // Ignore broken client connections.
                }
            }
        }
    }

    private static string ReadHttpHeader(NetworkStream stream)
    {
        var buffer = new byte[1024];
        var bytes = new List<byte>();
        var deadline = DateTime.UtcNow.AddSeconds(3);
        while (bytes.Count < 16384)
        {
            if (!stream.DataAvailable)
            {
                if (DateTime.UtcNow >= deadline)
                {
                    throw new IOException("Timed out reading HTTP request header.");
                }

                Thread.Sleep(10);
                continue;
            }

            var read = stream.Read(buffer, 0, buffer.Length);
            if (read <= 0)
            {
                break;
            }

            for (var i = 0; i < read; i++)
            {
                bytes.Add(buffer[i]);
            }

            var header = Encoding.ASCII.GetString(bytes.ToArray());
            var headerEnd = header.IndexOf("\r\n\r\n", StringComparison.Ordinal);
            if (headerEnd >= 0)
            {
                return header.Substring(0, headerEnd);
            }

            headerEnd = header.IndexOf("\n\n", StringComparison.Ordinal);
            if (headerEnd >= 0)
            {
                return header.Substring(0, headerEnd);
            }
        }

        return Encoding.ASCII.GetString(bytes.ToArray());
    }

    private static string GetRequestLine(string requestText)
    {
        if (string.IsNullOrEmpty(requestText))
        {
            return string.Empty;
        }

        var newline = requestText.IndexOf('\n');
        return (newline >= 0 ? requestText.Substring(0, newline) : requestText).Trim();
    }

    private static string BuildLatestResponse()
    {
        FigmaBridgeLocalSyncPackage package;
        lock (SyncRoot)
        {
            package = latestPackage;
        }

        if (package == null || package.acknowledged)
        {
            return "{\"ok\":true,\"hasPackage\":false,\"serverVersion\":\"" + ServerVersion + "\"}";
        }

        if (!File.Exists(package.manifestPath))
        {
            return "{\"ok\":false,\"hasPackage\":false,\"message\":\"manifest not found\",\"serverVersion\":\"" + ServerVersion + "\"}";
        }

        var manifestJson = File.ReadAllText(package.manifestPath, Encoding.UTF8);
        var builder = new StringBuilder();
        builder.Append("{\"ok\":true,\"hasPackage\":true");
        AppendProperty(builder, "serverVersion", ServerVersion);
        AppendProperty(builder, "packageId", package.packageId);
        AppendProperty(builder, "packagePath", package.packagePath);
        AppendProperty(builder, "manifestPath", package.manifestPath);
        AppendProperty(builder, "targetPageName", package.targetPageName);
        AppendProperty(builder, "targetKind", package.targetKind);
        AppendProperty(builder, "prefabPath", package.prefabPath);
        AppendProperty(builder, "prefabName", package.prefabName);
        AppendProperty(builder, "exportedAt", package.exportedAt);
        builder.Append(",\"manifest\":");
        builder.Append(manifestJson);
        builder.Append(",\"imageMap\":");
        AppendImageMap(builder, package.packagePath);
        builder.Append("}");
        return builder.ToString();
    }

    private static string BuildStatusResponse()
    {
        FigmaBridgeLocalSyncPackage package;
        lock (SyncRoot)
        {
            package = latestPackage;
        }

        var builder = new StringBuilder();
        builder.Append("{\"ok\":true");
        AppendProperty(builder, "serverVersion", ServerVersion);
        builder.Append(",\"hasPackage\":");
        builder.Append(package != null && !package.acknowledged ? "true" : "false");
        if (package != null)
        {
            AppendProperty(builder, "packageId", package.packageId);
            AppendProperty(builder, "prefabPath", package.prefabPath);
            AppendProperty(builder, "targetPageName", package.targetPageName);
        }

        builder.Append("}");
        return builder.ToString();
    }

    private static void AppendImageMap(StringBuilder builder, string packagePath)
    {
        builder.Append("{");
        var imagesDir = Path.Combine(packagePath, "images");
        if (!Directory.Exists(imagesDir))
        {
            builder.Append("}");
            return;
        }

        var files = Directory.GetFiles(imagesDir, "*.png", SearchOption.AllDirectories);
        Array.Sort(files, StringComparer.OrdinalIgnoreCase);
        var first = true;
        foreach (var file in files)
        {
            if (!first)
            {
                builder.Append(",");
            }

            first = false;
            var key = MakePackageRelativePath(packagePath, file);
            builder.Append("\"");
            builder.Append(JsonEscape(key));
            builder.Append("\":\"");
            builder.Append(Convert.ToBase64String(File.ReadAllBytes(file)));
            builder.Append("\"");
        }

        builder.Append("}");
    }

    private static void Acknowledge(string packageId)
    {
        if (string.IsNullOrEmpty(packageId))
        {
            return;
        }

        lock (SyncRoot)
        {
            if (latestPackage != null && string.Equals(latestPackage.packageId, packageId, StringComparison.Ordinal))
            {
                latestPackage.acknowledged = true;
                SaveLatestPackage();
            }
        }
    }

    private static void LoadLatestPackage()
    {
        lock (SyncRoot)
        {
            try
            {
                if (!File.Exists(PersistFile))
                {
                    return;
                }

                latestPackage = JsonUtility.FromJson<FigmaBridgeLocalSyncPackage>(File.ReadAllText(PersistFile, Encoding.UTF8));
            }
            catch (Exception ex)
            {
                latestPackage = null;
                Debug.LogWarning($"Figma Bridge local sync could not load persisted package: {ex.Message}");
            }
        }
    }

    private static void SaveLatestPackage()
    {
        try
        {
            Directory.CreateDirectory(PersistRoot);
            File.WriteAllText(PersistFile, JsonUtility.ToJson(latestPackage, true), Encoding.UTF8);
        }
        catch (Exception ex)
        {
            Debug.LogWarning($"Figma Bridge local sync could not persist latest package: {ex.Message}");
        }
    }

    private static void WriteJson(NetworkStream stream, int statusCode, string body)
    {
        var statusText = statusCode == 200 ? "OK" :
            statusCode == 204 ? "No Content" :
            statusCode == 400 ? "Bad Request" :
            statusCode == 404 ? "Not Found" : "Internal Server Error";
        var bodyBytes = Encoding.UTF8.GetBytes(body ?? string.Empty);
        var header =
            "HTTP/1.1 " + statusCode + " " + statusText + "\r\n" +
            "Access-Control-Allow-Origin: *\r\n" +
            "Access-Control-Allow-Methods: GET, POST, OPTIONS\r\n" +
            "Access-Control-Allow-Headers: Content-Type\r\n" +
            "Cache-Control: no-store\r\n" +
            "Content-Type: application/json; charset=utf-8\r\n" +
            "Content-Length: " + bodyBytes.Length + "\r\n" +
            "Connection: close\r\n\r\n";
        var headerBytes = Encoding.ASCII.GetBytes(header);
        stream.Write(headerBytes, 0, headerBytes.Length);
        if (bodyBytes.Length > 0)
        {
            stream.Write(bodyBytes, 0, bodyBytes.Length);
        }
    }

    private static void AppendProperty(StringBuilder builder, string key, string value)
    {
        builder.Append(",\"");
        builder.Append(JsonEscape(key));
        builder.Append("\":\"");
        builder.Append(JsonEscape(value));
        builder.Append("\"");
    }

    private static string JsonEscape(string value)
    {
        if (string.IsNullOrEmpty(value))
        {
            return string.Empty;
        }

        return value
            .Replace("\\", "\\\\")
            .Replace("\"", "\\\"")
            .Replace("\r", "\\r")
            .Replace("\n", "\\n")
            .Replace("\t", "\\t");
    }

    private static string ParseQueryValue(string path, string key)
    {
        var queryStart = path.IndexOf('?');
        if (queryStart < 0 || queryStart == path.Length - 1)
        {
            return string.Empty;
        }

        var query = path.Substring(queryStart + 1).Split('&');
        foreach (var item in query)
        {
            var equals = item.IndexOf('=');
            if (equals <= 0)
            {
                continue;
            }

            var itemKey = Uri.UnescapeDataString(item.Substring(0, equals));
            if (string.Equals(itemKey, key, StringComparison.OrdinalIgnoreCase))
            {
                return Uri.UnescapeDataString(item.Substring(equals + 1));
            }
        }

        return string.Empty;
    }

    private static string MakePackageRelativePath(string packagePath, string filePath)
    {
        var packageFullPath = Path.GetFullPath(packagePath).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        var fileFullPath = Path.GetFullPath(filePath);
        if (fileFullPath.StartsWith(packageFullPath, StringComparison.OrdinalIgnoreCase))
        {
            fileFullPath = fileFullPath.Substring(packageFullPath.Length).TrimStart(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        }

        return NormalizePath(fileFullPath);
    }

    private static string NormalizePath(string path)
    {
        return string.IsNullOrEmpty(path) ? string.Empty : path.Replace('\\', '/');
    }

    [Serializable]
    private class FigmaBridgeLocalSyncPackage
    {
        public string packageId;
        public string packagePath;
        public string manifestPath;
        public string targetPageName;
        public string targetKind;
        public string prefabPath;
        public string prefabName;
        public string exportedAt;
        public bool acknowledged;
    }
}
