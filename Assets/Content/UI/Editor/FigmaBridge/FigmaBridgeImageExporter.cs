using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEditor.Sprites;
using UnityEngine;

public static class FigmaBridgeImageExporter
{
    public static void ExportImages(FigmaBridgePackage package, string imagesFolder)
    {
        if (package == null || package.root == null)
        {
            return;
        }

        Directory.CreateDirectory(imagesFolder);
        var exported = new Dictionary<string, string>();
        var usedFileNames = new HashSet<string>();
        ExportNodeImages(package.root, imagesFolder, exported, usedFileNames);
    }

    private static void ExportNodeImages(FigmaBridgeNode node, string imagesFolder, Dictionary<string, string> exported, HashSet<string> usedFileNames)
    {
        foreach (var graphic in node.graphics)
        {
            if (graphic.sprite == null || string.IsNullOrEmpty(graphic.sprite.assetPath))
            {
                continue;
            }

            var key = $"{graphic.sprite.guid}:{graphic.sprite.localId}";
            var useRenderedSlicedImage = ShouldExportNineSlice(graphic);
            if (useRenderedSlicedImage)
            {
                key = $"{key}:sliced:{GetNodeTargetWidth(node)}x{GetNodeTargetHeight(node)}";
            }

            if (!exported.TryGetValue(key, out var imageFile))
            {
                imageFile = useRenderedSlicedImage
                    ? ExportRenderedNineSlicePng(node, graphic, imagesFolder, usedFileNames)
                    : ExportSpritePng(graphic.sprite, imagesFolder, usedFileNames);
                if (!string.IsNullOrEmpty(imageFile))
                {
                    exported[key] = imageFile;
                }
            }

            graphic.sprite.imageFile = imageFile;

            if (ShouldExportNineSlice(graphic))
            {
                graphic.nineSlice = BuildNineSliceMetadata(graphic.sprite);
            }
        }

        foreach (var child in node.children)
        {
            ExportNodeImages(child, imagesFolder, exported, usedFileNames);
        }
    }

    private static string ExportSpritePng(FigmaBridgeSprite spriteInfo, string imagesFolder, HashSet<string> usedFileNames)
    {
        var sprite = LoadSprite(spriteInfo);
        if (sprite == null)
        {
            Debug.LogWarning($"Figma Bridge could not load sprite: {spriteInfo.assetPath} ({spriteInfo.name})");
            return string.Empty;
        }

        var fileName = AllocateFileName(spriteInfo, usedFileNames);
        var absolutePath = Path.Combine(imagesFolder, fileName);

        if (TryCopySourceTexture(spriteInfo, absolutePath))
        {
            return $"images/{fileName}";
        }

        var texture = CreateSpriteTexture(sprite);
        if (texture == null)
        {
            Debug.LogWarning($"Figma Bridge could not export sprite texture: {spriteInfo.assetPath} ({spriteInfo.name})");
            return string.Empty;
        }

        File.WriteAllBytes(absolutePath, texture.EncodeToPNG());
        UnityEngine.Object.DestroyImmediate(texture);
        return $"images/{fileName}";
    }

    private static Sprite LoadSprite(FigmaBridgeSprite spriteInfo)
    {
        var assets = AssetDatabase.LoadAllAssetsAtPath(spriteInfo.assetPath);
        foreach (var asset in assets)
        {
            var sprite = asset as Sprite;
            if (sprite == null)
            {
                continue;
            }

            if (AssetDatabase.TryGetGUIDAndLocalFileIdentifier(sprite, out string _, out long localId) &&
                localId == spriteInfo.localId)
            {
                return sprite;
            }
        }

        return AssetDatabase.LoadAssetAtPath<Sprite>(spriteInfo.assetPath);
    }

    private static Texture2D CreateSpriteTexture(Sprite sprite)
    {
        var spriteTexture = SpriteUtility.GetSpriteTexture(sprite, false);
        if (spriteTexture != null)
        {
            var readable = CopyTextureToReadable(spriteTexture);
            if (HasVisiblePixels(readable))
            {
                return readable;
            }

            if (readable != null)
            {
                UnityEngine.Object.DestroyImmediate(readable);
            }
        }

        var texture = sprite.texture;
        if (texture == null)
        {
            return null;
        }

        Rect textureRect;
        try
        {
            textureRect = sprite.textureRect;
        }
        catch (Exception)
        {
            return CreateAssetPreviewTexture(sprite);
        }

        var x = Mathf.RoundToInt(textureRect.x);
        var y = Mathf.RoundToInt(textureRect.y);
        var width = Mathf.RoundToInt(textureRect.width);
        var height = Mathf.RoundToInt(textureRect.height);
        if (width <= 0 || height <= 0)
        {
            return null;
        }

        var output = new Texture2D(width, height, TextureFormat.RGBA32, false);
        var previous = RenderTexture.active;
        var renderTexture = RenderTexture.GetTemporary(width, height, 0, RenderTextureFormat.ARGB32);

        try
        {
            Graphics.CopyTexture(texture, 0, 0, x, y, width, height, renderTexture, 0, 0, 0, 0);
            RenderTexture.active = renderTexture;
            output.ReadPixels(new Rect(0, 0, width, height), 0, 0);
            output.Apply();
            return output;
        }
        catch (Exception)
        {
            try
            {
                var colors = texture.GetPixels(x, y, width, height);
                output.SetPixels(colors);
                output.Apply();
                return HasVisiblePixels(output) ? output : CreateAssetPreviewTexture(sprite);
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"Figma Bridge sprite export failed for {sprite.name}: {ex.Message}");
                UnityEngine.Object.DestroyImmediate(output);
                return null;
            }
        }
        finally
        {
            RenderTexture.active = previous;
            RenderTexture.ReleaseTemporary(renderTexture);
        }
    }

    private static bool TryCopySourceTexture(FigmaBridgeSprite spriteInfo, string absolutePath)
    {
        if (string.IsNullOrEmpty(spriteInfo.assetPath))
        {
            return false;
        }

        var extension = Path.GetExtension(spriteInfo.assetPath).ToLowerInvariant();
        if (extension != ".png")
        {
            return false;
        }

        var sourceTexture = AssetDatabase.LoadAssetAtPath<Texture2D>(spriteInfo.assetPath);
        if (sourceTexture == null)
        {
            return false;
        }

        var spriteCount = 0;
        var assets = AssetDatabase.LoadAllAssetsAtPath(spriteInfo.assetPath);
        foreach (var asset in assets)
        {
            if (asset is Sprite)
            {
                spriteCount++;
            }
        }

        var widthMatches = Mathf.Abs(sourceTexture.width - spriteInfo.rect.width) <= 2;
        var heightMatches = Mathf.Abs(sourceTexture.height - spriteInfo.rect.height) <= 2;
        if (spriteCount > 1 && (!widthMatches || !heightMatches))
        {
            return false;
        }

        var projectRoot = Directory.GetParent(Application.dataPath)?.FullName;
        if (string.IsNullOrEmpty(projectRoot))
        {
            return false;
        }

        var absoluteSourcePath = Path.Combine(projectRoot, spriteInfo.assetPath);
        if (!File.Exists(absoluteSourcePath))
        {
            return false;
        }

        File.Copy(absoluteSourcePath, absolutePath, true);
        return true;
    }

    private static bool ShouldExportNineSlice(FigmaBridgeGraphic graphic)
    {
        if (graphic == null || graphic.sprite == null || graphic.sprite.border == null)
        {
            return false;
        }

        if (!string.Equals(graphic.imageType, "Sliced", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        var border = graphic.sprite.border;
        return border.x > 0 || border.y > 0 || border.z > 0 || border.w > 0;
    }

    private static string ExportRenderedNineSlicePng(FigmaBridgeNode node, FigmaBridgeGraphic graphic, string imagesFolder, HashSet<string> usedFileNames)
    {
        var spriteInfo = graphic.sprite;
        var source = CreateSourceSpriteRegionTexture(spriteInfo);
        if (source == null)
        {
            return ExportSpritePng(spriteInfo, imagesFolder, usedFileNames);
        }

        var targetWidth = Mathf.Max(1, GetNodeTargetWidth(node, source.width));
        var targetHeight = Mathf.Max(1, GetNodeTargetHeight(node, source.height));
        var rendered = RenderNineSlice(source, spriteInfo.border, targetWidth, targetHeight);
        UnityEngine.Object.DestroyImmediate(source);

        if (rendered == null)
        {
            return ExportSpritePng(spriteInfo, imagesFolder, usedFileNames);
        }

        var baseName = !string.IsNullOrEmpty(spriteInfo.name) ? spriteInfo.name : "sliced";
        var fileName = AllocateFileName($"{baseName}_sliced_{targetWidth}x{targetHeight}", usedFileNames);
        var absolutePath = Path.Combine(imagesFolder, fileName);
        File.WriteAllBytes(absolutePath, rendered.EncodeToPNG());
        UnityEngine.Object.DestroyImmediate(rendered);
        return $"images/{fileName}";
    }

    private static FigmaBridgeNineSlice BuildNineSliceMetadata(FigmaBridgeSprite spriteInfo)
    {
        if (spriteInfo == null || spriteInfo.border == null)
        {
            return null;
        }

        return new FigmaBridgeNineSlice
        {
            enabled = true,
            left = spriteInfo.border.x,
            right = spriteInfo.border.z,
            top = spriteInfo.border.w,
            bottom = spriteInfo.border.y,
            sourceWidth = spriteInfo.rect != null ? spriteInfo.rect.width : 0,
            sourceHeight = spriteInfo.rect != null ? spriteInfo.rect.height : 0
        };
    }

    private static Texture2D RenderNineSlice(Texture2D source, FigmaBridgeVector4 border, int targetWidth, int targetHeight)
    {
        if (source == null || border == null || targetWidth <= 0 || targetHeight <= 0)
        {
            return null;
        }

        var sourceWidth = source.width;
        var sourceHeight = source.height;
        var sourceLeft = Mathf.Clamp(Mathf.RoundToInt(border.x), 0, sourceWidth);
        var sourceRight = Mathf.Clamp(Mathf.RoundToInt(border.z), 0, sourceWidth - sourceLeft);
        var sourceBottom = Mathf.Clamp(Mathf.RoundToInt(border.y), 0, sourceHeight);
        var sourceTop = Mathf.Clamp(Mathf.RoundToInt(border.w), 0, sourceHeight - sourceBottom);
        var sourceCenterWidth = Mathf.Max(0, sourceWidth - sourceLeft - sourceRight);
        var sourceCenterHeight = Mathf.Max(0, sourceHeight - sourceTop - sourceBottom);

        var destLeft = Mathf.Clamp(sourceLeft, 0, targetWidth);
        var destRight = Mathf.Clamp(sourceRight, 0, targetWidth - destLeft);
        var destBottom = Mathf.Clamp(sourceBottom, 0, targetHeight);
        var destTop = Mathf.Clamp(sourceTop, 0, targetHeight - destBottom);
        var destCenterWidth = Mathf.Max(0, targetWidth - destLeft - destRight);
        var destCenterHeight = Mathf.Max(0, targetHeight - destTop - destBottom);

        var output = new Texture2D(targetWidth, targetHeight, TextureFormat.RGBA32, false);
        var clear = new Color32[targetWidth * targetHeight];
        for (var i = 0; i < clear.Length; i++)
        {
            clear[i] = new Color32(0, 0, 0, 0);
        }
        output.SetPixels32(clear);

        BlitScaled(source, output, 0, sourceHeight - sourceTop, sourceLeft, sourceTop, 0, targetHeight - destTop, destLeft, destTop);
        BlitScaled(source, output, sourceLeft, sourceHeight - sourceTop, sourceCenterWidth, sourceTop, destLeft, targetHeight - destTop, destCenterWidth, destTop);
        BlitScaled(source, output, sourceWidth - sourceRight, sourceHeight - sourceTop, sourceRight, sourceTop, targetWidth - destRight, targetHeight - destTop, destRight, destTop);

        BlitScaled(source, output, 0, sourceBottom, sourceLeft, sourceCenterHeight, 0, destBottom, destLeft, destCenterHeight);
        BlitScaled(source, output, sourceLeft, sourceBottom, sourceCenterWidth, sourceCenterHeight, destLeft, destBottom, destCenterWidth, destCenterHeight);
        BlitScaled(source, output, sourceWidth - sourceRight, sourceBottom, sourceRight, sourceCenterHeight, targetWidth - destRight, destBottom, destRight, destCenterHeight);

        BlitScaled(source, output, 0, 0, sourceLeft, sourceBottom, 0, 0, destLeft, destBottom);
        BlitScaled(source, output, sourceLeft, 0, sourceCenterWidth, sourceBottom, destLeft, 0, destCenterWidth, destBottom);
        BlitScaled(source, output, sourceWidth - sourceRight, 0, sourceRight, sourceBottom, targetWidth - destRight, 0, destRight, destBottom);

        output.Apply();
        return output;
    }

    private static void BlitScaled(Texture2D source, Texture2D destination, int sourceX, int sourceY, int sourceWidth, int sourceHeight, int destX, int destY, int destWidth, int destHeight)
    {
        if (sourceWidth <= 0 || sourceHeight <= 0 || destWidth <= 0 || destHeight <= 0)
        {
            return;
        }

        for (var y = 0; y < destHeight; y++)
        {
            var sampleY = sourceY + Mathf.Clamp(Mathf.FloorToInt((y + 0.5f) * sourceHeight / destHeight), 0, sourceHeight - 1);
            for (var x = 0; x < destWidth; x++)
            {
                var sampleX = sourceX + Mathf.Clamp(Mathf.FloorToInt((x + 0.5f) * sourceWidth / destWidth), 0, sourceWidth - 1);
                destination.SetPixel(destX + x, destY + y, source.GetPixel(sampleX, sampleY));
            }
        }
    }

    private static int GetNodeTargetWidth(FigmaBridgeNode node, int fallback = 1)
    {
        if (node?.rectTransform?.rect != null && node.rectTransform.rect.width > 0)
        {
            return Mathf.RoundToInt(node.rectTransform.rect.width);
        }

        if (node?.rectTransform?.sizeDelta != null && Mathf.Abs(node.rectTransform.sizeDelta.x) > 0)
        {
            return Mathf.RoundToInt(Mathf.Abs(node.rectTransform.sizeDelta.x));
        }

        return Mathf.Max(1, fallback);
    }

    private static int GetNodeTargetHeight(FigmaBridgeNode node, int fallback = 1)
    {
        if (node?.rectTransform?.rect != null && node.rectTransform.rect.height > 0)
        {
            return Mathf.RoundToInt(node.rectTransform.rect.height);
        }

        if (node?.rectTransform?.sizeDelta != null && Mathf.Abs(node.rectTransform.sizeDelta.y) > 0)
        {
            return Mathf.RoundToInt(Mathf.Abs(node.rectTransform.sizeDelta.y));
        }

        return Mathf.Max(1, fallback);
    }

    private static FigmaBridgeNineSlice ExportNineSlice(FigmaBridgeSprite spriteInfo, string imagesFolder, HashSet<string> usedFileNames)
    {
        var source = CreateSourceSpriteRegionTexture(spriteInfo);
        if (source == null)
        {
            return null;
        }

        var width = source.width;
        var height = source.height;
        var border = spriteInfo.border;
        var left = Mathf.Clamp(Mathf.RoundToInt(border.x), 0, width);
        var right = Mathf.Clamp(Mathf.RoundToInt(border.z), 0, width - left);
        var bottom = Mathf.Clamp(Mathf.RoundToInt(border.y), 0, height);
        var top = Mathf.Clamp(Mathf.RoundToInt(border.w), 0, height - bottom);
        var centerWidth = Mathf.Max(0, width - left - right);
        var centerHeight = Mathf.Max(0, height - top - bottom);

        var nineSlice = new FigmaBridgeNineSlice
        {
            enabled = true,
            left = left,
            right = right,
            top = top,
            bottom = bottom,
            sourceWidth = width,
            sourceHeight = height
        };

        var baseName = !string.IsNullOrEmpty(spriteInfo.name) ? spriteInfo.name : "sprite";
        nineSlice.topLeftImage = ExportSlice(source, 0, height - top, left, top, baseName, "tl", imagesFolder, usedFileNames);
        nineSlice.topImage = ExportSlice(source, left, height - top, centerWidth, top, baseName, "t", imagesFolder, usedFileNames);
        nineSlice.topRightImage = ExportSlice(source, width - right, height - top, right, top, baseName, "tr", imagesFolder, usedFileNames);
        nineSlice.leftImage = ExportSlice(source, 0, bottom, left, centerHeight, baseName, "l", imagesFolder, usedFileNames);
        nineSlice.centerImage = ExportSlice(source, left, bottom, centerWidth, centerHeight, baseName, "c", imagesFolder, usedFileNames);
        nineSlice.rightImage = ExportSlice(source, width - right, bottom, right, centerHeight, baseName, "r", imagesFolder, usedFileNames);
        nineSlice.bottomLeftImage = ExportSlice(source, 0, 0, left, bottom, baseName, "bl", imagesFolder, usedFileNames);
        nineSlice.bottomImage = ExportSlice(source, left, 0, centerWidth, bottom, baseName, "b", imagesFolder, usedFileNames);
        nineSlice.bottomRightImage = ExportSlice(source, width - right, 0, right, bottom, baseName, "br", imagesFolder, usedFileNames);

        UnityEngine.Object.DestroyImmediate(source);
        return nineSlice;
    }

    private static Texture2D CreateSourceSpriteRegionTexture(FigmaBridgeSprite spriteInfo)
    {
        var source = LoadTextureFromSourceFile(spriteInfo.assetPath);
        if (source == null)
        {
            var sprite = LoadSprite(spriteInfo);
            return sprite != null ? CreateSpriteTexture(sprite) : null;
        }

        var rect = spriteInfo.rect;
        var x = Mathf.Clamp(Mathf.RoundToInt(rect.x), 0, source.width);
        var y = Mathf.Clamp(Mathf.RoundToInt(rect.y), 0, source.height);
        var width = Mathf.Clamp(Mathf.RoundToInt(rect.width), 0, source.width - x);
        var height = Mathf.Clamp(Mathf.RoundToInt(rect.height), 0, source.height - y);
        if (width <= 0 || height <= 0)
        {
            UnityEngine.Object.DestroyImmediate(source);
            return null;
        }

        var region = CropTexture(source, x, y, width, height);
        UnityEngine.Object.DestroyImmediate(source);
        return region;
    }

    private static Texture2D LoadTextureFromSourceFile(string assetPath)
    {
        if (string.IsNullOrEmpty(assetPath))
        {
            return null;
        }

        var extension = Path.GetExtension(assetPath).ToLowerInvariant();
        if (extension != ".png" && extension != ".jpg" && extension != ".jpeg")
        {
            return null;
        }

        var projectRoot = Directory.GetParent(Application.dataPath)?.FullName;
        if (string.IsNullOrEmpty(projectRoot))
        {
            return null;
        }

        var absoluteSourcePath = Path.Combine(projectRoot, assetPath);
        if (!File.Exists(absoluteSourcePath))
        {
            return null;
        }

        var texture = new Texture2D(2, 2, TextureFormat.RGBA32, false);
        if (texture.LoadImage(File.ReadAllBytes(absoluteSourcePath)))
        {
            return texture;
        }

        UnityEngine.Object.DestroyImmediate(texture);
        return null;
    }

    private static string ExportSlice(Texture2D source, int x, int y, int width, int height, string baseName, string sliceName, string imagesFolder, HashSet<string> usedFileNames)
    {
        if (source == null || width <= 0 || height <= 0)
        {
            return string.Empty;
        }

        var slice = CropTexture(source, x, y, width, height);
        if (slice == null)
        {
            return string.Empty;
        }

        var fileName = AllocateFileName($"{baseName}_9_{sliceName}", usedFileNames);
        var absolutePath = Path.Combine(imagesFolder, fileName);
        File.WriteAllBytes(absolutePath, slice.EncodeToPNG());
        UnityEngine.Object.DestroyImmediate(slice);
        return $"images/{fileName}";
    }

    private static Texture2D CropTexture(Texture2D source, int x, int y, int width, int height)
    {
        if (source == null || width <= 0 || height <= 0)
        {
            return null;
        }

        var output = new Texture2D(width, height, TextureFormat.RGBA32, false);
        var colors = source.GetPixels(x, y, width, height);
        output.SetPixels(colors);
        output.Apply();
        return output;
    }

    private static bool HasVisiblePixels(Texture2D texture)
    {
        if (texture == null)
        {
            return false;
        }

        try
        {
            var pixels = texture.GetPixels32();
            for (var i = 0; i < pixels.Length; i++)
            {
                if (pixels[i].a > 8)
                {
                    return true;
                }
            }
        }
        catch (Exception)
        {
            return true;
        }

        return false;
    }

    private static Texture2D CreateAssetPreviewTexture(Sprite sprite)
    {
        Texture2D preview = null;
        for (var i = 0; i < 20; i++)
        {
            preview = AssetPreview.GetAssetPreview(sprite);
            if (preview != null)
            {
                break;
            }

            if (!AssetPreview.IsLoadingAssetPreview(sprite.GetInstanceID()))
            {
                break;
            }

            System.Threading.Thread.Sleep(50);
        }

        if (preview == null)
        {
            preview = AssetPreview.GetMiniThumbnail(sprite) as Texture2D;
        }

        return preview != null ? CopyTextureToReadable(preview) : null;
    }

    private static Texture2D CopyTextureToReadable(Texture source)
    {
        var width = Mathf.Max(1, source.width);
        var height = Mathf.Max(1, source.height);
        var output = new Texture2D(width, height, TextureFormat.RGBA32, false);
        var previous = RenderTexture.active;
        var renderTexture = RenderTexture.GetTemporary(width, height, 0, RenderTextureFormat.ARGB32);

        try
        {
            Graphics.Blit(source, renderTexture);
            RenderTexture.active = renderTexture;
            output.ReadPixels(new Rect(0, 0, width, height), 0, 0);
            output.Apply();
            return output;
        }
        catch (Exception ex)
        {
            Debug.LogWarning($"Figma Bridge preview export failed: {ex.Message}");
            UnityEngine.Object.DestroyImmediate(output);
            return null;
        }
        finally
        {
            RenderTexture.active = previous;
            RenderTexture.ReleaseTemporary(renderTexture);
        }
    }

    private static string AllocateFileName(FigmaBridgeSprite spriteInfo, HashSet<string> usedFileNames)
    {
        var baseName = !string.IsNullOrEmpty(spriteInfo.name)
            ? spriteInfo.name
            : Path.GetFileNameWithoutExtension(spriteInfo.assetPath);

        var fileName = AllocateFileName(baseName, usedFileNames);
        return fileName;
    }

    private static string AllocateFileName(string baseName, HashSet<string> usedFileNames)
    {
        var fileName = MakeSafeFileName($"{baseName}.png");
        if (usedFileNames.Add(fileName))
        {
            return fileName;
        }

        var suffix = 2;

        fileName = MakeSafeFileName($"{baseName}_{suffix}.png");
        while (!usedFileNames.Add(fileName))
        {
            suffix++;
            fileName = MakeSafeFileName($"{baseName}_{suffix}.png");
        }

        return fileName;
    }

    private static string MakeSafeFileName(string value)
    {
        var invalid = Path.GetInvalidFileNameChars();
        var chars = value.ToCharArray();
        for (var i = 0; i < chars.Length; i++)
        {
            if (Array.IndexOf(invalid, chars[i]) >= 0)
            {
                chars[i] = '_';
            }
        }

        return new string(chars);
    }
}
