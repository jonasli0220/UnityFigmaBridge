using System;
using System.Collections.Generic;
using System.IO;
using TMPro;
using UnityEditor;
using UnityEngine;
using UnityEngine.UI;

public static class FigmaBridgeUnityImporter
{
    public const string DefaultImportRoot = "Assets/Content/UI/FigmaBridgeImports";

    [MenuItem("Tools/UI/Figma Bridge/Import Figma Restore JSON...", false, 2002)]
    public static void ImportRestoreJsonFromMenu()
    {
        var jsonPath = EditorUtility.OpenFilePanel("Import Figma Bridge Restore JSON", Application.dataPath, "json");
        if (string.IsNullOrEmpty(jsonPath))
        {
            return;
        }

        try
        {
            var result = ImportRestorePackageFromFile(jsonPath, DefaultImportRoot);
            EditorUtility.DisplayDialog(
                "Figma Bridge Import",
                $"Created {result.outputPrefabPath}\nUpdated nodes: {result.updatedNodes}\nMissing nodes: {result.missingNodes}\nReused sprites: {result.reusedSprites}\nChanged images: {result.changedImages}",
                "OK");
        }
        catch (Exception ex)
        {
            Debug.LogException(ex);
            EditorUtility.DisplayDialog("Figma Bridge Import Failed", ex.Message, "OK");
        }
    }

    public static FigmaBridgeUnityImportResult ImportRestorePackageFromFile(string jsonPath, string importRoot = null)
    {
        if (string.IsNullOrEmpty(jsonPath) || !File.Exists(jsonPath))
        {
            throw new FileNotFoundException("Restore JSON was not found.", jsonPath);
        }

        var json = File.ReadAllText(jsonPath);
        var package = JsonUtility.FromJson<FigmaBridgeFigmaRestorePackage>(json);
        if (package == null || package.source == null || package.root == null)
        {
            throw new InvalidOperationException("Invalid Figma Bridge restore package.");
        }

        var sourcePath = package.source.prefabPath;
        if (string.IsNullOrEmpty(sourcePath) && !string.IsNullOrEmpty(package.source.prefabGuid))
        {
            sourcePath = AssetDatabase.GUIDToAssetPath(package.source.prefabGuid);
        }

        if (string.IsNullOrEmpty(sourcePath) || AssetDatabase.LoadAssetAtPath<GameObject>(sourcePath) == null)
        {
            throw new InvalidOperationException($"Source prefab was not found: {package.source.prefabPath} ({package.source.prefabGuid})");
        }

        importRoot = string.IsNullOrEmpty(importRoot) ? DefaultImportRoot : importRoot;
        if (!Directory.Exists(importRoot))
        {
            Directory.CreateDirectory(importRoot);
        }

        var sourceName = Path.GetFileNameWithoutExtension(sourcePath);
        var outputPrefabPath = AssetDatabase.GenerateUniqueAssetPath($"{importRoot}/{sourceName}_figma_restored.prefab");
        var report = new FigmaBridgeUnityImportResult
        {
            sourcePrefabPath = sourcePath,
            outputPrefabPath = outputPrefabPath
        };

        var root = PrefabUtility.LoadPrefabContents(sourcePath);
        try
        {
            ApplyNode(root, package.root, report);
            PrefabUtility.SaveAsPrefabAsset(root, outputPrefabPath);
        }
        finally
        {
            PrefabUtility.UnloadPrefabContents(root);
        }

        WriteReport(report, jsonPath, importRoot, sourceName);
        AssetDatabase.Refresh();
        return report;
    }

    private static void ApplyNode(GameObject prefabRoot, FigmaBridgeFigmaRestoreNode restoreNode, FigmaBridgeUnityImportResult report)
    {
        if (restoreNode == null)
        {
            return;
        }

        var target = FindTarget(prefabRoot, restoreNode);
        if (target == null)
        {
            report.missingNodes++;
            report.messages.Add($"Missing node: {GetRestorePath(restoreNode)}");
            return;
        }

        report.updatedNodes++;
        target.SetActive(restoreNode.visible);
        ApplyRectTransform(target.GetComponent<RectTransform>(), restoreNode.bridgeNode != null ? restoreNode.bridgeNode.rectTransform : null);
        ApplyText(target, restoreNode, report);
        ApplyImage(target, restoreNode, report);

        if (restoreNode.children != null)
        {
            foreach (var child in restoreNode.children)
            {
                ApplyNode(prefabRoot, child, report);
            }
        }
    }

    private static GameObject FindTarget(GameObject prefabRoot, FigmaBridgeFigmaRestoreNode restoreNode)
    {
        var path = GetRestorePath(restoreNode);
        if (string.IsNullOrEmpty(path))
        {
            return prefabRoot;
        }

        var parts = path.Split('/');
        var index = parts.Length > 0 && string.Equals(parts[0], prefabRoot.name, StringComparison.Ordinal) ? 1 : 0;
        var current = prefabRoot.transform;
        for (var i = index; i < parts.Length; i++)
        {
            var child = current.Find(parts[i]);
            if (child == null)
            {
                return null;
            }

            current = child;
        }

        return current.gameObject;
    }

    private static string GetRestorePath(FigmaBridgeFigmaRestoreNode restoreNode)
    {
        return restoreNode != null && restoreNode.bridgeNode != null ? restoreNode.bridgeNode.path : string.Empty;
    }

    private static void ApplyRectTransform(RectTransform rectTransform, FigmaBridgeRectTransform source)
    {
        if (rectTransform == null || source == null)
        {
            return;
        }

        rectTransform.anchorMin = ToVector2(source.anchorMin, rectTransform.anchorMin);
        rectTransform.anchorMax = ToVector2(source.anchorMax, rectTransform.anchorMax);
        rectTransform.pivot = ToVector2(source.pivot, rectTransform.pivot);
        rectTransform.sizeDelta = ToVector2(source.sizeDelta, rectTransform.sizeDelta);
        rectTransform.anchoredPosition = ToVector2(source.anchoredPosition, rectTransform.anchoredPosition);
        rectTransform.localPosition = ToVector3(source.localPosition, rectTransform.localPosition);
        rectTransform.localEulerAngles = ToVector3(source.localEulerAngles, rectTransform.localEulerAngles);
        rectTransform.localScale = ToVector3(source.localScale, rectTransform.localScale);
    }

    private static void ApplyText(GameObject target, FigmaBridgeFigmaRestoreNode restoreNode, FigmaBridgeUnityImportResult report)
    {
        if (restoreNode.textLayers == null || restoreNode.textLayers.Count == 0)
        {
            return;
        }

        var textLayer = restoreNode.textLayers[0];
        var tmp = target.GetComponent<TMP_Text>();
        if (tmp != null)
        {
            tmp.text = textLayer.characters ?? string.Empty;
            tmp.fontSize = ResolveUnityFontSize(textLayer);
            if (textLayer.color != null)
            {
                tmp.color = ToColor(textLayer.color, tmp.color);
            }

            report.updatedTexts++;
            return;
        }

        var uiText = target.GetComponent<Text>();
        if (uiText != null)
        {
            uiText.text = textLayer.characters ?? string.Empty;
            uiText.fontSize = Mathf.RoundToInt(ResolveUnityFontSize(textLayer));
            if (textLayer.color != null)
            {
                uiText.color = ToColor(textLayer.color, uiText.color);
            }

            report.updatedTexts++;
        }
    }

    private static float ResolveUnityFontSize(FigmaBridgeFigmaRestoreText textLayer)
    {
        if (textLayer.source != null)
        {
            var sourceFigmaSize = textLayer.source.figmaFontSize > 0 ? textLayer.source.figmaFontSize : textLayer.source.fontSize;
            if (Mathf.Abs(textLayer.fontSize - sourceFigmaSize) < 0.01f)
            {
                return textLayer.source.fontSize > 0 ? textLayer.source.fontSize : textLayer.fontSize;
            }
        }

        return textLayer.fontSize > 0 ? textLayer.fontSize : 14f;
    }

    private static void ApplyImage(GameObject target, FigmaBridgeFigmaRestoreNode restoreNode, FigmaBridgeUnityImportResult report)
    {
        var image = target.GetComponent<Image>();
        if (image == null || restoreNode.imageSource == null || restoreNode.imageSource.sprite == null)
        {
            return;
        }

        var importedHash = restoreNode.imageSource.importedImageHash;
        var currentHash = restoreNode.currentImageHash;
        if (!string.IsNullOrEmpty(importedHash) && !string.IsNullOrEmpty(currentHash) && importedHash != currentHash)
        {
            report.changedImages++;
            report.messages.Add($"Changed image skipped: {GetRestorePath(restoreNode)} ({restoreNode.imageSource.sprite.assetPath})");
            return;
        }

        var sprite = LoadSprite(restoreNode.imageSource.sprite);
        if (sprite == null)
        {
            report.missingSprites++;
            report.messages.Add($"Missing sprite: {GetRestorePath(restoreNode)} ({restoreNode.imageSource.sprite.assetPath})");
            return;
        }

        image.sprite = sprite;
        if (!string.IsNullOrEmpty(restoreNode.imageSource.imageType) &&
            Enum.TryParse<Image.Type>(restoreNode.imageSource.imageType, out var imageType))
        {
            image.type = imageType;
        }

        image.preserveAspect = restoreNode.imageSource.preserveAspect;
        image.fillAmount = restoreNode.imageSource.fillAmount;
        report.reusedSprites++;
    }

    private static Sprite LoadSprite(FigmaBridgeRestoreSpriteSource source)
    {
        var assetPath = source.assetPath;
        if (string.IsNullOrEmpty(assetPath) && !string.IsNullOrEmpty(source.guid))
        {
            assetPath = AssetDatabase.GUIDToAssetPath(source.guid);
        }

        if (string.IsNullOrEmpty(assetPath))
        {
            return null;
        }

        var assets = AssetDatabase.LoadAllAssetsAtPath(assetPath);
        foreach (var asset in assets)
        {
            var sprite = asset as Sprite;
            if (sprite == null)
            {
                continue;
            }

            if (source.localId == 0)
            {
                return sprite;
            }

            if (AssetDatabase.TryGetGUIDAndLocalFileIdentifier(sprite, out string _, out long localId) &&
                localId == source.localId)
            {
                return sprite;
            }
        }

        return AssetDatabase.LoadAssetAtPath<Sprite>(assetPath);
    }

    private static void WriteReport(FigmaBridgeUnityImportResult report, string jsonPath, string importRoot, string sourceName)
    {
        var reportPath = AssetDatabase.GenerateUniqueAssetPath($"{importRoot}/{sourceName}_figma_import_report.txt");
        var lines = new List<string>
        {
            $"Figma Bridge Unity Import Report",
            $"Restore JSON: {jsonPath}",
            $"Source Prefab: {report.sourcePrefabPath}",
            $"Output Prefab: {report.outputPrefabPath}",
            $"Updated Nodes: {report.updatedNodes}",
            $"Missing Nodes: {report.missingNodes}",
            $"Updated Texts: {report.updatedTexts}",
            $"Reused Sprites: {report.reusedSprites}",
            $"Changed Images: {report.changedImages}",
            $"Missing Sprites: {report.missingSprites}",
            string.Empty,
            "Messages:"
        };
        lines.AddRange(report.messages);
        File.WriteAllLines(reportPath, lines);
        report.reportPath = reportPath;
    }

    private static Vector2 ToVector2(FigmaBridgeVector2 value, Vector2 fallback)
    {
        return value == null ? fallback : new Vector2(value.x, value.y);
    }

    private static Vector3 ToVector3(FigmaBridgeVector3 value, Vector3 fallback)
    {
        return value == null ? fallback : new Vector3(value.x, value.y, value.z);
    }

    private static Color ToColor(FigmaBridgeRestoreColor value, Color fallback)
    {
        return value == null ? fallback : new Color(value.r, value.g, value.b, value.a);
    }
}

[Serializable]
public class FigmaBridgeUnityImportResult
{
    public string sourcePrefabPath;
    public string outputPrefabPath;
    public string reportPath;
    public int updatedNodes;
    public int missingNodes;
    public int updatedTexts;
    public int reusedSprites;
    public int changedImages;
    public int missingSprites;
    public List<string> messages = new List<string>();
}

[Serializable]
public class FigmaBridgeFigmaRestorePackage
{
    public string schemaVersion;
    public string exporter;
    public string exportedAt;
    public FigmaBridgeFigmaRestoreSource source;
    public FigmaBridgeFigmaRestoreNode root;
}

[Serializable]
public class FigmaBridgeFigmaRestoreSource
{
    public string targetKind;
    public string prefabPath;
    public string prefabGuid;
    public string sourceHash;
}

[Serializable]
public class FigmaBridgeFigmaRestoreNode
{
    public string name;
    public string type;
    public bool visible;
    public float width;
    public float height;
    public float x;
    public float y;
    public float rotation;
    public string currentImageHash;
    public FigmaBridgeRestoreNodeData bridgeNode;
    public List<FigmaBridgeRestoreGraphicSource> graphics = new List<FigmaBridgeRestoreGraphicSource>();
    public FigmaBridgeRestoreImageSource imageSource;
    public FigmaBridgeLayoutGroup layoutGroup;
    public FigmaBridgeLayoutElement layoutElement;
    public FigmaBridgeContentSizeFitter contentSizeFitter;
    public List<FigmaBridgeFigmaRestoreText> textLayers = new List<FigmaBridgeFigmaRestoreText>();
    public List<FigmaBridgeFigmaRestoreNode> children = new List<FigmaBridgeFigmaRestoreNode>();
}

[Serializable]
public class FigmaBridgeRestoreNodeData
{
    public string path;
    public long localId;
    public bool activeSelf;
    public FigmaBridgeRectTransform rectTransform;
    public FigmaBridgePrefabReference prefabReference;
}

[Serializable]
public class FigmaBridgeFigmaRestoreText
{
    public string name;
    public bool visible;
    public string characters;
    public float fontSize;
    public FigmaBridgeRestoreTextSource source;
    public FigmaBridgeRestoreColor color;
}

[Serializable]
public class FigmaBridgeRestoreTextSource
{
    public string componentType;
    public bool enabled;
    public string text;
    public string color;
    public float fontSize;
    public float figmaFontSize;
    public string fontStyle;
    public string alignment;
    public string fontName;
    public string figmaFontName;
    public string fontPath;
    public string fontGuid;
    public long fontLocalId;
    public bool raycastTarget;
}

[Serializable]
public class FigmaBridgeRestoreGraphicSource
{
    public int index;
    public string componentType;
    public bool enabled;
    public string color;
    public string imageType;
    public bool preserveAspect;
    public string fillMethod;
    public float fillAmount;
    public FigmaBridgeRestoreSpriteSource sprite;
    public FigmaBridgeNineSlice nineSlice;
}

[Serializable]
public class FigmaBridgeRestoreImageSource
{
    public string componentType;
    public string imageType;
    public bool preserveAspect;
    public string fillMethod;
    public float fillAmount;
    public string imageFile;
    public string importedImageHash;
    public string pieceName;
    public FigmaBridgeRestoreSpriteSource sprite;
    public FigmaBridgeNineSlice nineSlice;
}

[Serializable]
public class FigmaBridgeRestoreSpriteSource
{
    public string name;
    public string imageFile;
    public string assetPath;
    public string guid;
    public long localId;
    public FigmaBridgeRect rect;
    public FigmaBridgeVector4 border;
    public float pixelsPerUnit;
}

[Serializable]
public class FigmaBridgeRestoreColor
{
    public float r;
    public float g;
    public float b;
    public float a;
}
