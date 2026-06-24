using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using Newtonsoft.Json;
using UnityEditor;
using UnityEngine;

public static class FigmaBridgeColorStyleExporter
{
    public const string DefaultSourceRelativePath = "game/cross/sgr_data/AB/ColorAreaData.py";
    public const string DefaultStyleNamespace = "style-color/Dragon";
    public const string DefaultPackageName = "dragon_style_color";

    private const string DataListToken = "DataList =";

    public static FigmaBridgeColorStylePackage ExportDragonColorStyles(string styleNamespace = DefaultStyleNamespace)
    {
        var projectRoot = Directory.GetParent(Application.dataPath).FullName;
        var sourcePath = Path.Combine(projectRoot, DefaultSourceRelativePath);
        if (!File.Exists(sourcePath))
        {
            throw new FileNotFoundException("ColorAreaData.py was not found.", sourcePath);
        }

        var sourceText = File.ReadAllText(sourcePath, Encoding.UTF8);
        var jsonText = ExtractDataListJson(sourceText);
        var rows = JsonConvert.DeserializeObject<List<ColorAreaDataRow>>(jsonText) ?? new List<ColorAreaDataRow>();

        var package = new FigmaBridgeColorStylePackage
        {
            schemaVersion = "1.0",
            exporterVersion = "0.2.0",
            exportedAt = DateTime.UtcNow.ToString("o"),
            targetKind = "style-color",
            styleNamespace = string.IsNullOrEmpty(styleNamespace) ? DefaultStyleNamespace : styleNamespace,
            source = new FigmaBridgeColorStyleSource
            {
                unityProject = Application.productName,
                unityVersion = Application.unityVersion,
                sourcePath = NormalizePath(DefaultSourceRelativePath),
                sourceHash = ComputeHash(sourceText)
            }
        };

        foreach (var row in rows)
        {
            if (row == null || string.IsNullOrEmpty(row.id) || string.IsNullOrEmpty(row.color))
            {
                continue;
            }

            if (!ColorUtility.TryParseHtmlString(row.color, out var color))
            {
                Debug.LogWarning($"Figma Bridge skipped invalid ColorArea color: {row.id} = {row.color}");
                continue;
            }

            package.styleColors.Add(new FigmaBridgeColorStyle
            {
                id = row.id,
                group = GetGroup(row.id),
                name = row.id,
                color = $"#{ColorUtility.ToHtmlStringRGBA(color)}",
                r = color.r,
                g = color.g,
                b = color.b,
                a = color.a
            });
        }

        return package;
    }

    private static string ExtractDataListJson(string sourceText)
    {
        var index = sourceText.IndexOf(DataListToken, StringComparison.Ordinal);
        if (index < 0)
        {
            throw new InvalidDataException("ColorAreaData.py does not contain DataList.");
        }

        return sourceText.Substring(index + DataListToken.Length).Trim();
    }

    private static string GetGroup(string id)
    {
        var index = id.IndexOf('_');
        return index > 0 ? id.Substring(0, index) : "Ungrouped";
    }

    private static string NormalizePath(string path)
    {
        return path.Replace('\\', '/');
    }

    private static string ComputeHash(string value)
    {
        using (var sha = SHA256.Create())
        {
            var bytes = sha.ComputeHash(Encoding.UTF8.GetBytes(value ?? string.Empty));
            var builder = new StringBuilder(bytes.Length * 2);
            foreach (var b in bytes)
            {
                builder.Append(b.ToString("x2"));
            }

            return builder.ToString();
        }
    }

    [Serializable]
    private class ColorAreaDataRow
    {
        public string id;
        public string color;
    }
}
