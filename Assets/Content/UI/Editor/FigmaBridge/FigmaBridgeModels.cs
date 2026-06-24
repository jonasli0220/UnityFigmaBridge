using System;
using System.Collections.Generic;

[Serializable]
public class FigmaBridgePackage
{
    public string schemaVersion;
    public string exporterVersion;
    public string exportedAt;
    public string targetKind;
    public FigmaBridgeSourceInfo source;
    public FigmaBridgeExportOptions options;
    public FigmaBridgeNode root;
    public List<FigmaBridgeAssetRef> assets = new List<FigmaBridgeAssetRef>();
}

[Serializable]
public class FigmaBridgeColorStylePackage
{
    public string schemaVersion;
    public string exporterVersion;
    public string exportedAt;
    public string targetKind;
    public string styleNamespace;
    public FigmaBridgeColorStyleSource source;
    public List<FigmaBridgeColorStyle> styleColors = new List<FigmaBridgeColorStyle>();
}

[Serializable]
public class FigmaBridgeColorStyleSource
{
    public string unityProject;
    public string unityVersion;
    public string sourcePath;
    public string sourceHash;
}

[Serializable]
public class FigmaBridgeColorStyle
{
    public string id;
    public string group;
    public string name;
    public string color;
    public float r;
    public float g;
    public float b;
    public float a;
}

[Serializable]
public class FigmaBridgeSourceInfo
{
    public string unityProject;
    public string unityVersion;
    public string prefabName;
    public string prefabPath;
    public string prefabGuid;
    public long prefabLocalId;
    public string sourceHash;
}

[Serializable]
public class FigmaBridgeExportOptions
{
    public bool includeInactive;
    public bool includeUnsupportedComponents;
    public bool includeScriptFields;
    public bool excludeEditorOnly;
    public bool excludeVxNodes;
    public bool initializeInactiveBeforeExport;
}

[Serializable]
public class FigmaBridgeAssetRef
{
    public string kind;
    public string name;
    public string assetPath;
    public string guid;
    public long localId;
}

[Serializable]
public class FigmaBridgeNode
{
    public string name;
    public string path;
    public bool activeSelf;
    public bool activeInHierarchy;
    public int siblingIndex;
    public int layer;
    public string tag;
    public long localId;
    public FigmaBridgePrefabReference prefabReference;
    public FigmaBridgeRectTransform rectTransform;
    public FigmaBridgeCanvas canvas;
    public FigmaBridgeLayoutGroup layoutGroup;
    public FigmaBridgeLayoutElement layoutElement;
    public FigmaBridgeContentSizeFitter contentSizeFitter;
    public List<FigmaBridgeGraphic> graphics = new List<FigmaBridgeGraphic>();
    public List<FigmaBridgeText> texts = new List<FigmaBridgeText>();
    public List<FigmaBridgeInteraction> interactions = new List<FigmaBridgeInteraction>();
    public List<FigmaBridgeAnimation> animations = new List<FigmaBridgeAnimation>();
    public List<FigmaBridgeComponentRef> components = new List<FigmaBridgeComponentRef>();
    public List<FigmaBridgeNode> children = new List<FigmaBridgeNode>();
}

[Serializable]
public class FigmaBridgeRectTransform
{
    public FigmaBridgeVector2 anchorMin;
    public FigmaBridgeVector2 anchorMax;
    public FigmaBridgeVector2 anchoredPosition;
    public FigmaBridgeVector2 sizeDelta;
    public FigmaBridgeVector2 pivot;
    public FigmaBridgeVector3 localPosition;
    public FigmaBridgeVector3 localEulerAngles;
    public FigmaBridgeVector3 localScale;
    public FigmaBridgeRect rect;
}

[Serializable]
public class FigmaBridgeCanvas
{
    public int sortingOrder;
    public string sortingLayerName;
    public bool overrideSorting;
    public float scaleFactor;
}

[Serializable]
public class FigmaBridgeLayoutGroup
{
    public string componentType;
    public bool enabled;
    public FigmaBridgePadding padding;
    public string childAlignment;
    public float spacing;
    public bool childControlWidth;
    public bool childControlHeight;
    public bool childForceExpandWidth;
    public bool childForceExpandHeight;
    public bool childScaleWidth;
    public bool childScaleHeight;
    public bool reverseArrangement;
    public FigmaBridgeVector2 cellSize;
    public FigmaBridgeVector2 gridSpacing;
    public string startCorner;
    public string startAxis;
    public string constraint;
    public int constraintCount;
}

[Serializable]
public class FigmaBridgeLayoutElement
{
    public bool enabled;
    public bool ignoreLayout;
    public float minWidth;
    public float minHeight;
    public float preferredWidth;
    public float preferredHeight;
    public float flexibleWidth;
    public float flexibleHeight;
    public int layoutPriority;
}

[Serializable]
public class FigmaBridgeContentSizeFitter
{
    public bool enabled;
    public string horizontalFit;
    public string verticalFit;
}

[Serializable]
public class FigmaBridgeGraphic
{
    public string componentType;
    public bool enabled;
    public string color;
    public bool raycastTarget;
    public string materialGuid;
    public long materialLocalId;
    public string materialPath;
    public FigmaBridgeSprite sprite;
    public string imageType;
    public bool preserveAspect;
    public string fillMethod;
    public float fillAmount;
    public FigmaBridgeNineSlice nineSlice;
}

[Serializable]
public class FigmaBridgeNineSlice
{
    public bool enabled;
    public float left;
    public float right;
    public float top;
    public float bottom;
    public float sourceWidth;
    public float sourceHeight;
    public string topLeftImage;
    public string topImage;
    public string topRightImage;
    public string leftImage;
    public string centerImage;
    public string rightImage;
    public string bottomLeftImage;
    public string bottomImage;
    public string bottomRightImage;
}

[Serializable]
public class FigmaBridgeSprite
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
public class FigmaBridgeText
{
    public string componentType;
    public bool enabled;
    public string text;
    public string color;
    public float fontSize;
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
public class FigmaBridgeInteraction
{
    public string componentType;
    public bool enabled;
    public bool interactable;
    public string transition;
    public string targetGraphicPath;
    public string navigationMode;
    public bool isOn;
}

[Serializable]
public class FigmaBridgeAnimation
{
    public string componentType;
    public bool enabled;
    public string controllerName;
    public string controllerPath;
    public string controllerGuid;
    public long controllerLocalId;
    public bool applyRootMotion;
}

[Serializable]
public class FigmaBridgeComponentRef
{
    public string type;
    public bool enabled;
    public string scriptName;
    public string scriptPath;
    public string scriptGuid;
    public long scriptLocalId;
}

[Serializable]
public class FigmaBridgePrefabReference
{
    public bool isPrefabInstance;
    public bool isPrefabInstanceRoot;
    public string instanceRootPath;
    public string sourcePrefabName;
    public string sourcePrefabPath;
    public string sourcePrefabGuid;
    public long sourceLocalId;
}

[Serializable]
public class FigmaBridgeVector2
{
    public float x;
    public float y;
}

[Serializable]
public class FigmaBridgeVector3
{
    public float x;
    public float y;
    public float z;
}

[Serializable]
public class FigmaBridgeVector4
{
    public float x;
    public float y;
    public float z;
    public float w;
}

[Serializable]
public class FigmaBridgePadding
{
    public int left;
    public int right;
    public int top;
    public int bottom;
}

[Serializable]
public class FigmaBridgeRect
{
    public float x;
    public float y;
    public float width;
    public float height;
}
