using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using TMPro;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

public enum FigmaBridgeTargetKind
{
    Frame,
    Component
}

public static class FigmaBridgeExporter
{
    public const string ExporterVersion = "0.1.0";
    public const string SchemaVersion = "1.0";
    public const string DefaultExportRoot = "Assets/Content/UI/FigmaBridgeExports";

    public static FigmaBridgePackage ExportPrefab(GameObject prefabAsset, FigmaBridgeTargetKind targetKind, FigmaBridgeExportOptions options)
    {
        if (prefabAsset == null)
        {
            throw new ArgumentNullException(nameof(prefabAsset));
        }

        var prefabPath = AssetDatabase.GetAssetPath(prefabAsset);
        if (string.IsNullOrEmpty(prefabPath) || !prefabPath.EndsWith(".prefab", StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException("Figma Bridge only supports prefab assets.");
        }

        var package = new FigmaBridgePackage
        {
            schemaVersion = SchemaVersion,
            exporterVersion = ExporterVersion,
            exportedAt = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"),
            targetKind = targetKind.ToString(),
            options = options,
            source = BuildSourceInfo(prefabAsset, prefabPath)
        };

        var assetRefs = new Dictionary<string, FigmaBridgeAssetRef>();
        var originalStates = new Dictionary<string, FigmaBridgeOriginalNodeState>();
        var originalPrefabReferences = new Dictionary<string, FigmaBridgePrefabReference>();
        CaptureOriginalStates(prefabAsset, prefabAsset.name, true, originalStates);
        CaptureOriginalPrefabReferences(prefabAsset, prefabAsset.name, prefabPath, originalPrefabReferences);

        var context = new FigmaBridgeExportContext
        {
            rootPrefabPath = prefabPath,
            convertNestedPrefabs = targetKind != FigmaBridgeTargetKind.Component,
            originalStates = originalStates,
            originalPrefabReferences = originalPrefabReferences
        };

        var exportRoot = prefabAsset;
        var previewScene = new Scene();
        var hasPreviewScene = false;

        try
        {
            if (options.initializeInactiveBeforeExport)
            {
                previewScene = EditorSceneManager.NewPreviewScene();
                hasPreviewScene = true;
                exportRoot = PrefabUtility.InstantiatePrefab(prefabAsset, previewScene) as GameObject;
                if (exportRoot == null)
                {
                    exportRoot = UnityEngine.Object.Instantiate(prefabAsset);
                    SceneManager.MoveGameObjectToScene(exportRoot, previewScene);
                }

                exportRoot.hideFlags = HideFlags.HideAndDontSave;
                InitializeForExport(exportRoot);
            }

            package.root = ExportNode(exportRoot, prefabAsset.name, options, assetRefs, context);
            package.assets.AddRange(assetRefs.Values);
        }
        finally
        {
            if (exportRoot != null && exportRoot != prefabAsset)
            {
                UnityEngine.Object.DestroyImmediate(exportRoot);
            }

            if (hasPreviewScene)
            {
                EditorSceneManager.ClosePreviewScene(previewScene);
            }
        }

        return package;
    }

    private static FigmaBridgeSourceInfo BuildSourceInfo(GameObject prefabAsset, string prefabPath)
    {
        TryGetAssetIdentity(prefabAsset, out var guid, out var localId, out _);
        return new FigmaBridgeSourceInfo
        {
            unityProject = PlayerSettings.productName,
            unityVersion = Application.unityVersion,
            prefabName = prefabAsset.name,
            prefabPath = prefabPath,
            prefabGuid = guid,
            prefabLocalId = localId,
            sourceHash = ComputeAssetHash(prefabPath)
        };
    }

    private static FigmaBridgeNode ExportNode(GameObject go, string path, FigmaBridgeExportOptions options, Dictionary<string, FigmaBridgeAssetRef> assetRefs, FigmaBridgeExportContext context)
    {
        TryGetAssetIdentity(go, out _, out var localId, out _);
        var originalState = context.GetOriginalState(path, go);
        var originalPrefabReference = context.GetOriginalPrefabReference(path);
        var prefabReference = context.convertNestedPrefabs
            ? originalPrefabReference ?? ExportPrefabReference(go, context)
            : null;

        var node = new FigmaBridgeNode
        {
            name = go.name,
            path = path,
            activeSelf = originalState.activeSelf,
            activeInHierarchy = originalState.activeInHierarchy,
            siblingIndex = go.transform.GetSiblingIndex(),
            layer = go.layer,
            tag = go.tag,
            localId = localId,
            prefabReference = prefabReference
        };

        var rectTransform = go.GetComponent<RectTransform>();
        if (rectTransform != null)
        {
            node.rectTransform = ExportRectTransform(rectTransform);
            if ((prefabReference != null || originalPrefabReference != null) && originalState.rectTransform != null)
            {
                node.rectTransform = originalState.rectTransform;
            }
        }

        var canvas = go.GetComponent<Canvas>();
        if (canvas != null)
        {
            node.canvas = new FigmaBridgeCanvas
            {
                sortingOrder = canvas.sortingOrder,
                sortingLayerName = canvas.sortingLayerName,
                overrideSorting = canvas.overrideSorting,
                scaleFactor = canvas.scaleFactor
            };
        }

        ExportLayout(go, node);
        ExportGraphics(go, node, assetRefs);
        ExportTexts(go, node, assetRefs);
        ExportInteractions(go, node);
        ExportAnimations(go, node, assetRefs);
        ExportComponentRefs(go, node, options);

        foreach (Transform child in go.transform)
        {
            var childPath = $"{path}/{child.name}";
            if (ShouldSkip(child.gameObject, childPath, options, context))
            {
                continue;
            }

            node.children.Add(ExportNode(child.gameObject, childPath, options, assetRefs, context));
        }

        return node;
    }

    private static bool ShouldSkip(GameObject go, string path, FigmaBridgeExportOptions options, FigmaBridgeExportContext context)
    {
        var originalState = context.GetOriginalState(path, go);
        if (!options.includeInactive && !originalState.activeSelf)
        {
            return true;
        }

        if (context.ShouldSkipInactiveNestedPrefabChild(path, originalState))
        {
            return true;
        }

        if (ShouldSkipByName(go, options))
        {
            return true;
        }

        return options.excludeEditorOnly && go.CompareTag("EditorOnly");
    }

    private static bool ShouldSkipByName(GameObject go, FigmaBridgeExportOptions options)
    {
        if (!options.excludeVxNodes || go == null)
        {
            return false;
        }

        return string.Equals(go.name, "vx", StringComparison.OrdinalIgnoreCase) ||
               go.name.StartsWith("vx_", StringComparison.OrdinalIgnoreCase);
    }

    private static FigmaBridgeRectTransform ExportRectTransform(RectTransform rectTransform)
    {
        return new FigmaBridgeRectTransform
        {
            anchorMin = ToVector2(rectTransform.anchorMin),
            anchorMax = ToVector2(rectTransform.anchorMax),
            anchoredPosition = ToVector2(rectTransform.anchoredPosition),
            sizeDelta = ToVector2(rectTransform.sizeDelta),
            pivot = ToVector2(rectTransform.pivot),
            localPosition = ToVector3(rectTransform.localPosition),
            localEulerAngles = ToVector3(rectTransform.localEulerAngles),
            localScale = ToVector3(rectTransform.localScale),
            rect = ToRect(rectTransform.rect)
        };
    }

    private static void ExportLayout(GameObject go, FigmaBridgeNode node)
    {
        var layoutGroup = go.GetComponent<LayoutGroup>();
        if (layoutGroup != null)
        {
            node.layoutGroup = ExportLayoutGroup(layoutGroup);
        }

        var layoutElement = go.GetComponent<LayoutElement>();
        if (layoutElement != null)
        {
            node.layoutElement = new FigmaBridgeLayoutElement
            {
                enabled = layoutElement.enabled,
                ignoreLayout = layoutElement.ignoreLayout,
                minWidth = layoutElement.minWidth,
                minHeight = layoutElement.minHeight,
                preferredWidth = layoutElement.preferredWidth,
                preferredHeight = layoutElement.preferredHeight,
                flexibleWidth = layoutElement.flexibleWidth,
                flexibleHeight = layoutElement.flexibleHeight,
                layoutPriority = layoutElement.layoutPriority
            };
        }

        var contentSizeFitter = go.GetComponent<ContentSizeFitter>();
        if (contentSizeFitter != null)
        {
            node.contentSizeFitter = new FigmaBridgeContentSizeFitter
            {
                enabled = contentSizeFitter.enabled,
                horizontalFit = contentSizeFitter.horizontalFit.ToString(),
                verticalFit = contentSizeFitter.verticalFit.ToString()
            };
        }
    }

    private static FigmaBridgeLayoutGroup ExportLayoutGroup(LayoutGroup layoutGroup)
    {
        var item = new FigmaBridgeLayoutGroup
        {
            componentType = layoutGroup.GetType().Name,
            enabled = layoutGroup.enabled,
            padding = ToPadding(layoutGroup.padding),
            childAlignment = layoutGroup.childAlignment.ToString()
        };

        var horizontalOrVertical = layoutGroup as HorizontalOrVerticalLayoutGroup;
        if (horizontalOrVertical != null)
        {
            item.spacing = horizontalOrVertical.spacing;
            item.childControlWidth = GetBoolMember(horizontalOrVertical, "childControlWidth", false);
            item.childControlHeight = GetBoolMember(horizontalOrVertical, "childControlHeight", false);
            item.childForceExpandWidth = GetBoolMember(horizontalOrVertical, "childForceExpandWidth", false);
            item.childForceExpandHeight = GetBoolMember(horizontalOrVertical, "childForceExpandHeight", false);
            item.childScaleWidth = GetBoolMember(horizontalOrVertical, "childScaleWidth", false);
            item.childScaleHeight = GetBoolMember(horizontalOrVertical, "childScaleHeight", false);
            item.reverseArrangement = GetBoolMember(horizontalOrVertical, "reverseArrangement", false);
        }

        var grid = layoutGroup as GridLayoutGroup;
        if (grid != null)
        {
            item.cellSize = ToVector2(grid.cellSize);
            item.gridSpacing = ToVector2(grid.spacing);
            item.startCorner = grid.startCorner.ToString();
            item.startAxis = grid.startAxis.ToString();
            item.constraint = grid.constraint.ToString();
            item.constraintCount = grid.constraintCount;
        }

        return item;
    }

    private static void ExportGraphics(GameObject go, FigmaBridgeNode node, Dictionary<string, FigmaBridgeAssetRef> assetRefs)
    {
        foreach (var graphic in go.GetComponents<Graphic>())
        {
            if (graphic is Text || graphic is TMP_Text)
            {
                continue;
            }

            if (IsEmptyRaycastGraphic(graphic))
            {
                continue;
            }

            var item = new FigmaBridgeGraphic
            {
                componentType = graphic.GetType().Name,
                enabled = graphic.enabled,
                color = ToColor(graphic.color),
                raycastTarget = graphic.raycastTarget
            };

            AddMaterial(graphic.material, item, assetRefs);

            var image = graphic as Image;
            if (image != null)
            {
                item.sprite = ExportSprite(image.sprite, assetRefs);
                item.imageType = image.type.ToString();
                item.preserveAspect = image.preserveAspect;
                item.fillMethod = image.fillMethod.ToString();
                item.fillAmount = image.fillAmount;
            }

            node.graphics.Add(item);
        }
    }

    private static void ExportTexts(GameObject go, FigmaBridgeNode node, Dictionary<string, FigmaBridgeAssetRef> assetRefs)
    {
        foreach (var text in go.GetComponents<Text>())
        {
            var item = new FigmaBridgeText
            {
                componentType = text.GetType().Name,
                enabled = text.enabled,
                text = text.text,
                color = ToColor(text.color),
                fontSize = text.fontSize,
                fontStyle = text.fontStyle.ToString(),
                alignment = text.alignment.ToString(),
                raycastTarget = text.raycastTarget
            };

            AddFont(text.font, item, assetRefs);
            item.figmaFontName = MapFigmaFontName(item.fontName);
            node.texts.Add(item);
        }

        foreach (var text in go.GetComponents<TMP_Text>())
        {
            var item = new FigmaBridgeText
            {
                componentType = text.GetType().Name,
                enabled = text.enabled,
                text = text.text,
                color = ToColor(text.color),
                fontSize = text.fontSize,
                fontStyle = text.fontStyle.ToString(),
                alignment = text.alignment.ToString(),
                raycastTarget = text.raycastTarget
            };

            AddTmpFont(text.font, item, assetRefs);
            item.figmaFontName = MapFigmaFontName(item.fontName);
            node.texts.Add(item);
        }
    }

    private static void ExportInteractions(GameObject go, FigmaBridgeNode node)
    {
        foreach (var selectable in go.GetComponents<Selectable>())
        {
            var item = new FigmaBridgeInteraction
            {
                componentType = selectable.GetType().Name,
                enabled = selectable.enabled,
                interactable = selectable.interactable,
                transition = selectable.transition.ToString(),
                targetGraphicPath = selectable.targetGraphic != null ? GetTransformPath(selectable.targetGraphic.transform) : string.Empty,
                navigationMode = selectable.navigation.mode.ToString()
            };

            var toggle = selectable as Toggle;
            if (toggle != null)
            {
                item.isOn = toggle.isOn;
            }

            node.interactions.Add(item);
        }
    }

    private static void ExportAnimations(GameObject go, FigmaBridgeNode node, Dictionary<string, FigmaBridgeAssetRef> assetRefs)
    {
        foreach (var animator in go.GetComponents<Animator>())
        {
            var item = new FigmaBridgeAnimation
            {
                componentType = animator.GetType().Name,
                enabled = animator.enabled,
                applyRootMotion = animator.applyRootMotion
            };

            if (animator.runtimeAnimatorController != null)
            {
                AddAsset(animator.runtimeAnimatorController, "AnimatorController", assetRefs, out var asset);
                item.controllerName = animator.runtimeAnimatorController.name;
                item.controllerPath = asset.assetPath;
                item.controllerGuid = asset.guid;
                item.controllerLocalId = asset.localId;
            }

            node.animations.Add(item);
        }
    }

    private static void ExportComponentRefs(GameObject go, FigmaBridgeNode node, FigmaBridgeExportOptions options)
    {
        if (!options.includeUnsupportedComponents && !options.includeScriptFields)
        {
            return;
        }

        foreach (var component in go.GetComponents<Component>())
        {
            if (component == null)
            {
                node.components.Add(new FigmaBridgeComponentRef { type = "MissingScript" });
                continue;
            }

            if (!options.includeUnsupportedComponents && IsSupportedUiComponent(component))
            {
                continue;
            }

            var componentRef = new FigmaBridgeComponentRef
            {
                type = component.GetType().FullName,
                enabled = !(component is Behaviour behaviour) || behaviour.enabled
            };

            var monoBehaviour = component as MonoBehaviour;
            var script = monoBehaviour != null ? MonoScript.FromMonoBehaviour(monoBehaviour) : null;
            if (script != null && TryGetAssetIdentity(script, out var guid, out var localId, out var scriptPath))
            {
                componentRef.scriptName = script.name;
                componentRef.scriptPath = scriptPath;
                componentRef.scriptGuid = guid;
                componentRef.scriptLocalId = localId;
            }

            node.components.Add(componentRef);
        }
    }

    private static bool IsSupportedUiComponent(Component component)
    {
        return component is RectTransform ||
               component is Canvas ||
               component is LayoutGroup ||
               component is LayoutElement ||
               component is ContentSizeFitter ||
               component is Graphic ||
               component is Selectable ||
               component is Animator;
    }

    private static bool IsEmptyRaycastGraphic(Graphic graphic)
    {
        if (graphic == null)
        {
            return false;
        }

        var typeName = graphic.GetType().Name;
        if (typeName.IndexOf("Raycast", StringComparison.OrdinalIgnoreCase) < 0)
        {
            return false;
        }

        return !(graphic is Image) && !(graphic is RawImage);
    }

    private static FigmaBridgePrefabReference ExportPrefabReference(GameObject go, FigmaBridgeExportContext context)
    {
        if (go == null)
        {
            return null;
        }

        var sourcePath = GetPrefabSourcePath(go, context.rootPrefabPath);
        return CreatePrefabReference(go.name, GetTransformPath(go.transform), sourcePath, context.rootPrefabPath);
    }

    private static void AddMaterial(Material material, FigmaBridgeGraphic graphic, Dictionary<string, FigmaBridgeAssetRef> assetRefs)
    {
        if (material == null)
        {
            return;
        }

        AddAsset(material, "Material", assetRefs, out var asset);
        graphic.materialPath = asset.assetPath;
        graphic.materialGuid = asset.guid;
        graphic.materialLocalId = asset.localId;
    }

    private static void AddFont(Font font, FigmaBridgeText text, Dictionary<string, FigmaBridgeAssetRef> assetRefs)
    {
        if (font == null)
        {
            return;
        }

        AddAsset(font, "Font", assetRefs, out var asset);
        text.fontName = font.name;
        text.fontPath = asset.assetPath;
        text.fontGuid = asset.guid;
        text.fontLocalId = asset.localId;
    }

    private static void AddTmpFont(TMP_FontAsset font, FigmaBridgeText text, Dictionary<string, FigmaBridgeAssetRef> assetRefs)
    {
        if (font == null)
        {
            return;
        }

        AddAsset(font, "TMPFont", assetRefs, out var asset);
        text.fontName = font.name;
        text.fontPath = asset.assetPath;
        text.fontGuid = asset.guid;
        text.fontLocalId = asset.localId;
    }

    private static string MapFigmaFontName(string unityFontName)
    {
        if (string.IsNullOrEmpty(unityFontName))
        {
            return string.Empty;
        }

        if (string.Equals(unityFontName, "uifont", StringComparison.OrdinalIgnoreCase))
        {
            return "uifont_zh-Hans";
        }

        if (string.Equals(unityFontName, "uifont_num", StringComparison.OrdinalIgnoreCase))
        {
            return "uifont_title";
        }

        if (string.Equals(unityFontName, "uifont_title", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(unityFontName, "uifont_title_special", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(unityFontName, "uifont_title+special", StringComparison.OrdinalIgnoreCase))
        {
            return "uifont_title_zh-Hans";
        }

        return unityFontName;
    }

    private static FigmaBridgeSprite ExportSprite(Sprite sprite, Dictionary<string, FigmaBridgeAssetRef> assetRefs)
    {
        if (sprite == null)
        {
            return null;
        }

        AddAsset(sprite, "Sprite", assetRefs, out var asset);
        return new FigmaBridgeSprite
        {
            name = sprite.name,
            assetPath = asset.assetPath,
            guid = asset.guid,
            localId = asset.localId,
            rect = ToRect(sprite.rect),
            border = ToVector4(sprite.border),
            pixelsPerUnit = sprite.pixelsPerUnit
        };
    }

    private static void AddAsset(UnityEngine.Object obj, string kind, Dictionary<string, FigmaBridgeAssetRef> assetRefs, out FigmaBridgeAssetRef asset)
    {
        if (!TryGetAssetIdentity(obj, out var guid, out var localId, out var assetPath))
        {
            asset = new FigmaBridgeAssetRef
            {
                kind = kind,
                name = obj != null ? obj.name : string.Empty
            };
            return;
        }

        var key = $"{guid}:{localId}";
        if (!assetRefs.TryGetValue(key, out asset))
        {
            asset = new FigmaBridgeAssetRef
            {
                kind = kind,
                name = obj.name,
                assetPath = assetPath,
                guid = guid,
                localId = localId
            };
            assetRefs.Add(key, asset);
        }
    }

    private static bool TryGetAssetIdentity(UnityEngine.Object obj, out string guid, out long localId, out string assetPath)
    {
        guid = string.Empty;
        localId = 0;
        assetPath = string.Empty;

        if (obj == null)
        {
            return false;
        }

        assetPath = AssetDatabase.GetAssetPath(obj);
        if (string.IsNullOrEmpty(assetPath))
        {
            var source = PrefabUtility.GetCorrespondingObjectFromSource(obj);
            if (source != null && source != obj)
            {
                return TryGetAssetIdentity(source, out guid, out localId, out assetPath);
            }
        }

        if (string.IsNullOrEmpty(assetPath))
        {
            return false;
        }

        guid = AssetDatabase.AssetPathToGUID(assetPath);
        if (AssetDatabase.TryGetGUIDAndLocalFileIdentifier(obj, out string _, out long id))
        {
            localId = id;
        }

        return true;
    }

    private static string ComputeAssetHash(string assetPath)
    {
        var fullPath = Path.GetFullPath(assetPath);
        if (!File.Exists(fullPath))
        {
            return string.Empty;
        }

        using (var sha1 = SHA1.Create())
        using (var stream = File.OpenRead(fullPath))
        {
            var hash = sha1.ComputeHash(stream);
            var builder = new StringBuilder(hash.Length * 2);
            foreach (var b in hash)
            {
                builder.Append(b.ToString("x2"));
            }

            return builder.ToString();
        }
    }

    private static string GetTransformPath(Transform transform)
    {
        if (transform == null)
        {
            return string.Empty;
        }

        var names = new Stack<string>();
        var current = transform;
        while (current != null)
        {
            names.Push(current.name);
            current = current.parent;
        }

        return string.Join("/", names.ToArray());
    }

    private static string ToColor(Color color)
    {
        return $"#{ColorUtility.ToHtmlStringRGBA(color)}";
    }

    private static FigmaBridgeVector2 ToVector2(Vector2 value)
    {
        return new FigmaBridgeVector2 { x = value.x, y = value.y };
    }

    private static FigmaBridgeVector3 ToVector3(Vector3 value)
    {
        return new FigmaBridgeVector3 { x = value.x, y = value.y, z = value.z };
    }

    private static FigmaBridgeVector4 ToVector4(Vector4 value)
    {
        return new FigmaBridgeVector4 { x = value.x, y = value.y, z = value.z, w = value.w };
    }

    private static FigmaBridgePadding ToPadding(RectOffset value)
    {
        if (value == null)
        {
            return new FigmaBridgePadding();
        }

        return new FigmaBridgePadding
        {
            left = value.left,
            right = value.right,
            top = value.top,
            bottom = value.bottom
        };
    }

    private static FigmaBridgeRect ToRect(Rect value)
    {
        return new FigmaBridgeRect { x = value.x, y = value.y, width = value.width, height = value.height };
    }

    private static bool GetBoolMember(object target, string name, bool fallback)
    {
        if (target == null || string.IsNullOrEmpty(name))
        {
            return fallback;
        }

        var type = target.GetType();
        var property = type.GetProperty(name);
        if (property != null && property.PropertyType == typeof(bool))
        {
            return (bool)property.GetValue(target, null);
        }

        var field = type.GetField(name);
        if (field != null && field.FieldType == typeof(bool))
        {
            return (bool)field.GetValue(target);
        }

        return fallback;
    }

    private static void CaptureOriginalStates(GameObject go, string path, bool parentActive, Dictionary<string, FigmaBridgeOriginalNodeState> states)
    {
        var activeInHierarchy = parentActive && go.activeSelf;
        var rectTransform = go.GetComponent<RectTransform>();
        states[path] = new FigmaBridgeOriginalNodeState
        {
            activeSelf = go.activeSelf,
            activeInHierarchy = activeInHierarchy,
            rectTransform = rectTransform != null ? ExportRectTransform(rectTransform) : null
        };

        foreach (Transform child in go.transform)
        {
            CaptureOriginalStates(child.gameObject, $"{path}/{child.name}", activeInHierarchy, states);
        }
    }

    private static void CaptureOriginalPrefabReferences(GameObject go, string path, string rootPrefabPath, Dictionary<string, FigmaBridgePrefabReference> references)
    {
        var sourcePath = GetPrefabSourcePath(go, rootPrefabPath);
        var parentSourcePath = go.transform.parent != null ? GetPrefabSourcePath(go.transform.parent.gameObject, rootPrefabPath) : string.Empty;
        var reference = CreatePrefabReference(go.name, path, sourcePath, rootPrefabPath);
        if (reference != null && !string.Equals(sourcePath, parentSourcePath, StringComparison.OrdinalIgnoreCase))
        {
            references[path] = reference;
        }

        foreach (Transform child in go.transform)
        {
            CaptureOriginalPrefabReferences(child.gameObject, $"{path}/{child.name}", rootPrefabPath, references);
        }
    }

    private static string GetPrefabSourcePath(GameObject go, string rootPrefabPath)
    {
        if (go == null)
        {
            return string.Empty;
        }

        rootPrefabPath = NormalizeAssetPath(rootPrefabPath);

        var source = PrefabUtility.GetCorrespondingObjectFromSource(go);
        var sourcePath = source != null ? NormalizeAssetPath(AssetDatabase.GetAssetPath(source)) : string.Empty;
        if (!string.IsNullOrEmpty(sourcePath) &&
            !string.Equals(sourcePath, rootPrefabPath, StringComparison.OrdinalIgnoreCase))
        {
            return sourcePath;
        }

        sourcePath = NormalizeAssetPath(PrefabUtility.GetPrefabAssetPathOfNearestInstanceRoot(go));
        if (!string.IsNullOrEmpty(sourcePath))
        {
            return sourcePath;
        }

        return sourcePath;
    }

    private static FigmaBridgePrefabReference CreatePrefabReference(string nodeName, string instanceRootPath, string sourcePath, string rootPrefabPath)
    {
        sourcePath = NormalizeAssetPath(sourcePath);
        rootPrefabPath = NormalizeAssetPath(rootPrefabPath);
        if (string.IsNullOrEmpty(sourcePath) ||
            string.Equals(sourcePath, rootPrefabPath, StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        var sourcePrefab = AssetDatabase.LoadAssetAtPath<GameObject>(sourcePath);
        TryGetAssetIdentity(sourcePrefab, out var sourceGuid, out var sourceLocalId, out _);

        return new FigmaBridgePrefabReference
        {
            isPrefabInstance = true,
            isPrefabInstanceRoot = true,
            instanceRootPath = instanceRootPath,
            sourcePrefabName = Path.GetFileNameWithoutExtension(sourcePath) ?? nodeName,
            sourcePrefabPath = sourcePath,
            sourcePrefabGuid = sourceGuid,
            sourceLocalId = sourceLocalId
        };
    }

    private static string NormalizeAssetPath(string assetPath)
    {
        return string.IsNullOrEmpty(assetPath) ? string.Empty : assetPath.Replace("\\", "/");
    }

    private static void InitializeForExport(GameObject root)
    {
        SetActiveRecursive(root.transform);
        Canvas.ForceUpdateCanvases();

        foreach (var rectTransform in root.GetComponentsInChildren<RectTransform>(true))
        {
            LayoutRebuilder.ForceRebuildLayoutImmediate(rectTransform);
        }

        Canvas.ForceUpdateCanvases();
    }

    private static void SetActiveRecursive(Transform transform)
    {
        transform.gameObject.SetActive(true);
        foreach (Transform child in transform)
        {
            SetActiveRecursive(child);
        }
    }

    private class FigmaBridgeExportContext
    {
        public string rootPrefabPath;
        public bool convertNestedPrefabs;
        public Dictionary<string, FigmaBridgeOriginalNodeState> originalStates;
        public Dictionary<string, FigmaBridgePrefabReference> originalPrefabReferences;

        public FigmaBridgeOriginalNodeState GetOriginalState(string path, GameObject fallback)
        {
            if (originalStates != null && originalStates.TryGetValue(path, out var state))
            {
                return state;
            }

            return new FigmaBridgeOriginalNodeState
            {
                activeSelf = fallback != null && fallback.activeSelf,
                activeInHierarchy = fallback != null && fallback.activeInHierarchy
            };
        }

        public FigmaBridgePrefabReference GetOriginalPrefabReference(string path)
        {
            if (originalPrefabReferences != null && originalPrefabReferences.TryGetValue(path, out var reference))
            {
                return reference;
            }

            return null;
        }

        public bool ShouldSkipInactiveNestedPrefabChild(string path, FigmaBridgeOriginalNodeState state)
        {
            if (convertNestedPrefabs || state == null || state.activeSelf)
            {
                return false;
            }

            if (originalPrefabReferences == null)
            {
                return false;
            }

            foreach (var referencePath in originalPrefabReferences.Keys)
            {
                if (!string.Equals(path, referencePath, StringComparison.OrdinalIgnoreCase) &&
                    path.StartsWith(referencePath + "/", StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }

            return false;
        }
    }

    private class FigmaBridgeOriginalNodeState
    {
        public bool activeSelf;
        public bool activeInHierarchy;
        public FigmaBridgeRectTransform rectTransform;
    }
}
