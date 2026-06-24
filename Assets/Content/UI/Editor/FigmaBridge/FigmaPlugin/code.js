figma.showUI(__html__, { width: 380, height: 460 });

const DEFAULT_FONT = { family: 'Inter', style: 'Regular' };
const BRIDGE_NAMESPACE = 'unity.figmaBridge';
const loadedFonts = {};
let availableFontsPromise = null;
let componentCache = {};
let createdComponents = [];

figma.ui.onmessage = async (message) => {
  if (!message) {
    return;
  }

  try {
    if (message.type === 'export-selection') {
      const payload = exportSelectionForUnity();
      figma.ui.postMessage({ type: 'export-restore-package', payload });
      return;
    }

    if (message.type !== 'import-package') {
      return;
    }

    const payload = message.payload;
    if (!payload || !payload.manifest) {
      throw new Error('Invalid Figma Bridge package.');
    }

    componentCache = {};
    createdComponents = [];
    if (isColorStylePackage(payload.manifest)) {
      figma.ui.postMessage({ type: 'status', text: 'Syncing color styles...' });
      const result = await syncColorStyles(payload.manifest);
      figma.ui.postMessage({ type: 'done', text: `Synced ${result.total} color styles (${result.created} created, ${result.updated} updated).` });
      return;
    }

    if (!payload.manifest.root) {
      throw new Error('Invalid Figma Bridge prefab package.');
    }

    const targetPage = await resolveImportPage(payload.options && payload.options.targetPageName);
    figma.ui.postMessage({ type: 'status', text: `Creating Figma nodes on ${targetPage.name}...` });
    const root = await createRoot(payload.manifest, payload.imageMap || {});
    targetPage.appendChild(root);
    placeRootOnTargetPage(root, targetPage);
    layoutCreatedComponents(root);
    const viewNodes = [root].concat(createdComponents);
    targetPage.selection = [root];
    figma.viewport.scrollAndZoomIntoView(viewNodes);

    const exportRestoreAfterImport = payload.options && payload.options.exportRestoreAfterImport;
    if (exportRestoreAfterImport) {
      figma.ui.postMessage({ type: 'export-restore-package', payload: exportRootForUnity(root) });
    }

    figma.ui.postMessage({
      type: 'done',
      text: exportRestoreAfterImport
        ? `Imported ${root.name} to ${targetPage.name}. Restore JSON download started.`
        : `Imported ${root.name} to ${targetPage.name}.`
    });
  } catch (error) {
    figma.ui.postMessage({ type: 'error', text: `Import failed:\n${error.message || error}` });
  }
};

async function resolveImportPage(targetPageName) {
  const name = String(targetPageName || '').trim();
  if (!name) {
    return figma.currentPage;
  }

  let page = figma.root.children.find(item => item.type === 'PAGE' && item.name === name);
  if (!page) {
    page = figma.createPage();
    page.name = name;
  }

  if (figma.currentPage !== page) {
    if (typeof figma.setCurrentPageAsync === 'function') {
      await figma.setCurrentPageAsync(page);
    } else {
      figma.currentPage = page;
    }
  }

  return page;
}

function isColorStylePackage(manifest) {
  return String(manifest.targetKind || '').toLowerCase() === 'style-color' ||
    Array.isArray(manifest.styleColors);
}

async function syncColorStyles(manifest) {
  const colors = Array.isArray(manifest.styleColors) ? manifest.styleColors : [];
  const namespace = trimSlashes(manifest.styleNamespace || 'style-color/Dragon');
  const existingStyles = await getLocalPaintStyles();
  const existingByName = {};
  for (const style of existingStyles) {
    existingByName[style.name] = style;
  }

  let created = 0;
  let updated = 0;
  for (const item of colors) {
    if (!item || !item.id) {
      continue;
    }

    const styleName = buildColorStyleName(namespace, item);
    let style = existingByName[styleName];
    if (!style) {
      style = figma.createPaintStyle();
      style.name = styleName;
      existingByName[styleName] = style;
      created++;
    } else {
      updated++;
    }

    const color = normalizeStyleColor(item);
    style.paints = [{
      type: 'SOLID',
      color: { r: color.r, g: color.g, b: color.b },
      opacity: color.a
    }];
    style.description = `Dragon Unity ColorArea: ${item.id} ${item.color || ''}`.trim();
    setStylePluginData(style, 'figmaBridgeStyleColor', {
      id: item.id || '',
      group: item.group || '',
      color: item.color || '',
      sourcePath: manifest.source ? manifest.source.sourcePath || '' : '',
      sourceHash: manifest.source ? manifest.source.sourceHash || '' : ''
    });
  }

  return { total: colors.length, created, updated };
}

async function getLocalPaintStyles() {
  if (typeof figma.getLocalPaintStylesAsync === 'function') {
    return await figma.getLocalPaintStylesAsync();
  }
  return figma.getLocalPaintStyles();
}

function buildColorStyleName(namespace, item) {
  const group = sanitizeStylePathSegment(item.group || getColorGroup(item.id));
  const name = sanitizeStylePathSegment(item.name || item.id);
  return `${namespace}/${group}/${name}`;
}

function getColorGroup(id) {
  const text = String(id || '');
  const index = text.indexOf('_');
  return index > 0 ? text.slice(0, index) : 'Ungrouped';
}

function sanitizeStylePathSegment(value) {
  return String(value || 'Unnamed').replace(/[\\/]+/g, '-').trim() || 'Unnamed';
}

function trimSlashes(value) {
  return String(value || '').replace(/^\/+|\/+$/g, '');
}

function normalizeStyleColor(item) {
  if (Number.isFinite(Number(item.r)) && Number.isFinite(Number(item.g)) && Number.isFinite(Number(item.b))) {
    return {
      r: clamp01(Number(item.r)),
      g: clamp01(Number(item.g)),
      b: clamp01(Number(item.b)),
      a: clamp01(Number.isFinite(Number(item.a)) ? Number(item.a) : 1)
    };
  }
  return parseColor(item.color || '#000000FF');
}

function clamp01(value) {
  return Math.max(0, Math.min(1, value));
}

function setStylePluginData(style, key, value) {
  if (!style) {
    return;
  }

  const serialized = JSON.stringify(value);
  if (typeof style.setSharedPluginData === 'function') {
    style.setSharedPluginData(BRIDGE_NAMESPACE, key, serialized);
    return;
  }

  if (typeof style.setPluginData === 'function') {
    style.setPluginData(key, serialized);
  }
}

async function createRoot(manifest, imageMap) {
  const isComponent = String(manifest.targetKind || '').toLowerCase() === 'component';
  const root = isComponent ? figma.createComponent() : figma.createFrame();
  root.name = manifest.source && manifest.source.prefabName ? manifest.source.prefabName : manifest.root.name;

  await applyNode(root, manifest.root, null, imageMap, true);
  setBridgePluginData(root, 'figmaBridgeSource', {
    targetKind: manifest.targetKind,
    prefabPath: manifest.source ? manifest.source.prefabPath : '',
    prefabGuid: manifest.source ? manifest.source.prefabGuid : '',
    sourceHash: manifest.source ? manifest.source.sourceHash : ''
  });

  return root;
}

async function createChild(node, parentFrame, imageMap, parentNode) {
  if (isNestedPrefabRoot(node)) {
    return await createNestedPrefabInstance(node, parentFrame, imageMap, parentNode);
  }

  const frame = figma.createFrame();
  frame.name = node.name || 'Unity Node';
  parentFrame.appendChild(frame);
  await applyNode(frame, node, parentFrame, imageMap, false, parentNode);
  return frame;
}

async function createNestedPrefabInstance(node, parentFrame, imageMap, parentNode) {
  const source = await getOrCreateNestedComponent(node, imageMap);
  const instance = source.createInstance();
  instance.name = node.name || source.name;
  parentFrame.appendChild(instance);

  const size = getNodeSize(node, { width: parentFrame.width, height: parentFrame.height });
  if (typeof instance.resize === 'function') {
    instance.resize(size.width, size.height);
  }

  if (isManagedByParentLayout(parentNode, node)) {
    applyLayoutChildSizing(instance, node, parentNode, size);
  } else {
    if (isIgnoredByParentLayout(parentNode, node)) {
      setAbsoluteLayoutPositioning(instance);
    }
    applyUnityTransform(instance, node, parentFrame.width, parentFrame.height, size.width, size.height);
    applyConstraints(instance, node);
  }
  instance.visible = node.activeSelf !== false;
  setBridgeNodePluginData(instance, node, buildGraphicsPluginData(node.graphics || []));

  return instance;
}

async function getOrCreateNestedComponent(node, imageMap) {
  const ref = node.prefabReference || {};
  const key = ref.sourcePrefabGuid || ref.sourcePrefabPath || node.path || node.name;
  if (componentCache[key]) {
    return componentCache[key];
  }

  const component = figma.createComponent();
  component.name = ref.sourcePrefabName || node.name || 'Unity Component';
  figma.currentPage.appendChild(component);
  await applyNode(component, node, null, imageMap, true);
  component.visible = true;
  setBridgePluginData(component, 'figmaBridgeSource', {
    targetKind: 'Component',
    prefabPath: ref.sourcePrefabPath || '',
    prefabGuid: ref.sourcePrefabGuid || '',
    sourceLocalId: ref.sourceLocalId || 0,
    instanceRootPath: ref.instanceRootPath || ''
  });

  componentCache[key] = component;
  createdComponents.push(component);
  return component;
}

function isNestedPrefabRoot(node) {
  return !!(node && node.prefabReference && node.prefabReference.isPrefabInstanceRoot);
}

function layoutCreatedComponents(root) {
  let y = root.y;
  const x = root.x + root.width + 80;
  for (const component of createdComponents) {
    component.x = x;
    component.y = y;
    y += component.height + 40;
  }
}

function placeRootOnTargetPage(root, targetPage) {
  const importedRoots = targetPage.children.filter(node => node !== root && readPluginJson(node, 'figmaBridgeSource'));
  if (importedRoots.length === 0) {
    root.x = 0;
    root.y = 0;
    return;
  }

  let maxY = -Infinity;
  for (const node of importedRoots) {
    maxY = Math.max(maxY, numberOr(node.y, 0) + numberOr(node.height, 0));
  }

  root.x = 0;
  root.y = Number.isFinite(maxY) ? Math.max(0, maxY + 80) : 0;
}

async function applyNode(frame, node, parentFrame, imageMap, isRoot, parentNode) {
  frame.clipsContent = false;
  frame.layoutMode = 'NONE';
  frame.visible = node.activeSelf !== false;

  const parentSize = parentFrame ? { width: parentFrame.width, height: parentFrame.height } : null;
  const size = getNodeSize(node, parentSize);
  frame.resize(size.width, size.height);

  if (!isRoot && parentFrame) {
    if (isManagedByParentLayout(parentNode, node)) {
      applyLayoutChildSizing(frame, node, parentNode, size);
    } else {
      if (isIgnoredByParentLayout(parentNode, node)) {
        setAbsoluteLayoutPositioning(frame);
      }
      applyUnityTransform(frame, node, parentFrame.width, parentFrame.height, size.width, size.height);
      applyConstraints(frame, node);
    }
  }

  applyLayoutContainer(frame, node);
  applyContentSizeFitter(frame, node);

  const fillMetadata = applyFills(frame, node, imageMap, size);
  setBridgeNodePluginData(frame, node, fillMetadata);

  if (node.texts && node.texts.length > 0) {
    await createTextLayer(frame, node.texts[0], size.width, size.height);
  }

  const children = getLayoutChildrenInFigmaOrder(node);
  for (const child of children) {
    await createChild(child, frame, imageMap, node);
  }
}

function getLayoutChildrenInFigmaOrder(node) {
  const children = (node.children || []).slice();
  const layoutGroup = getEnabledLayoutGroup(node);
  if (layoutGroup && layoutGroup.reverseArrangement === true && !isGridLayoutGroup(layoutGroup)) {
    children.reverse();
  }
  return children;
}

function applyLayoutContainer(frame, node) {
  const layoutGroup = getEnabledLayoutGroup(node);
  if (!layoutGroup) {
    return;
  }

  const type = String(layoutGroup.componentType || '');
  if (type === 'HorizontalLayoutGroup') {
    frame.layoutMode = 'HORIZONTAL';
    frame.itemSpacing = numberOr(layoutGroup.spacing, 0);
  } else if (type === 'VerticalLayoutGroup') {
    frame.layoutMode = 'VERTICAL';
    frame.itemSpacing = numberOr(layoutGroup.spacing, 0);
  } else if (type === 'GridLayoutGroup') {
    const startAxis = String(layoutGroup.startAxis || 'Horizontal');
    const gridSpacing = layoutGroup.gridSpacing || {};
    frame.layoutMode = startAxis === 'Vertical' ? 'VERTICAL' : 'HORIZONTAL';
    frame.itemSpacing = numberOr(frame.layoutMode === 'VERTICAL' ? gridSpacing.y : gridSpacing.x, 0);
    trySet(frame, 'layoutWrap', 'WRAP');
    trySet(frame, 'counterAxisSpacing', numberOr(frame.layoutMode === 'VERTICAL' ? gridSpacing.x : gridSpacing.y, 0));
  } else {
    return;
  }

  const padding = layoutGroup.padding || {};
  frame.paddingLeft = numberOr(padding.left, 0);
  frame.paddingRight = numberOr(padding.right, 0);
  frame.paddingTop = numberOr(padding.top, 0);
  frame.paddingBottom = numberOr(padding.bottom, 0);

  applyLayoutAlignment(frame, layoutGroup);
  applyContentSizeFitterToAutoLayout(frame, node);
}

function applyLayoutAlignment(frame, layoutGroup) {
  const alignment = parseUnityAlignment(layoutGroup.childAlignment || 'UpperLeft');
  if (frame.layoutMode === 'HORIZONTAL') {
    frame.primaryAxisAlignItems = alignment.horizontal;
    frame.counterAxisAlignItems = alignment.vertical;
  } else if (frame.layoutMode === 'VERTICAL') {
    frame.primaryAxisAlignItems = alignment.vertical;
    frame.counterAxisAlignItems = alignment.horizontal;
  }
}

function parseUnityAlignment(value) {
  const text = String(value || '');
  const vertical = text.indexOf('Lower') >= 0 ? 'MAX' : text.indexOf('Middle') >= 0 ? 'CENTER' : 'MIN';
  const horizontal = text.indexOf('Right') >= 0 ? 'MAX' : text.indexOf('Center') >= 0 ? 'CENTER' : 'MIN';
  return { horizontal, vertical };
}

function applyContentSizeFitter(frame, node) {
  if (!node || !node.contentSizeFitter || node.contentSizeFitter.enabled === false) {
    return;
  }

  setLayoutSizing(frame, 'horizontal', mapFitToSizing(node.contentSizeFitter.horizontalFit));
  setLayoutSizing(frame, 'vertical', mapFitToSizing(node.contentSizeFitter.verticalFit));
}

function applyContentSizeFitterToAutoLayout(frame, node) {
  if (!node || !node.contentSizeFitter || node.contentSizeFitter.enabled === false) {
    frame.primaryAxisSizingMode = 'FIXED';
    frame.counterAxisSizingMode = 'FIXED';
    return;
  }

  const horizontalFit = mapFitToAutoLayoutSizing(node.contentSizeFitter.horizontalFit);
  const verticalFit = mapFitToAutoLayoutSizing(node.contentSizeFitter.verticalFit);
  if (frame.layoutMode === 'HORIZONTAL') {
    frame.primaryAxisSizingMode = horizontalFit;
    frame.counterAxisSizingMode = verticalFit;
  } else if (frame.layoutMode === 'VERTICAL') {
    frame.primaryAxisSizingMode = verticalFit;
    frame.counterAxisSizingMode = horizontalFit;
  }
}

function applyLayoutChildSizing(figmaNode, node, parentNode, size) {
  const layoutGroup = getEnabledLayoutGroup(parentNode);
  if (!layoutGroup) {
    return;
  }

  let width = size.width;
  let height = size.height;
  if (isGridLayoutGroup(layoutGroup) && layoutGroup.cellSize) {
    width = positiveNumber(layoutGroup.cellSize.x) || width;
    height = positiveNumber(layoutGroup.cellSize.y) || height;
    resizeNode(figmaNode, width, height);
  }

  applyLayoutElementSizing(figmaNode, node.layoutElement || {}, layoutGroup, width, height);
  trySet(figmaNode, 'layoutPositioning', 'AUTO');
}

function applyLayoutElementSizing(figmaNode, layoutElement, layoutGroup, width, height) {
  const type = String(layoutGroup.componentType || '');
  const flexibleWidth = numberOr(layoutElement.flexibleWidth, -1);
  const flexibleHeight = numberOr(layoutElement.flexibleHeight, -1);
  const fillWidth = layoutGroup.childForceExpandWidth === true || flexibleWidth > 0;
  const fillHeight = layoutGroup.childForceExpandHeight === true || flexibleHeight > 0;

  if (type === 'HorizontalLayoutGroup') {
    setLayoutSizing(figmaNode, 'horizontal', fillWidth ? 'FILL' : 'FIXED');
    setLayoutSizing(figmaNode, 'vertical', fillHeight ? 'FILL' : 'FIXED');
    trySet(figmaNode, 'layoutGrow', fillWidth ? 1 : 0);
    trySet(figmaNode, 'layoutAlign', fillHeight ? 'STRETCH' : 'INHERIT');
  } else if (type === 'VerticalLayoutGroup') {
    setLayoutSizing(figmaNode, 'horizontal', fillWidth ? 'FILL' : 'FIXED');
    setLayoutSizing(figmaNode, 'vertical', fillHeight ? 'FILL' : 'FIXED');
    trySet(figmaNode, 'layoutGrow', fillHeight ? 1 : 0);
    trySet(figmaNode, 'layoutAlign', fillWidth ? 'STRETCH' : 'INHERIT');
  } else if (type === 'GridLayoutGroup') {
    setLayoutSizing(figmaNode, 'horizontal', 'FIXED');
    setLayoutSizing(figmaNode, 'vertical', 'FIXED');
    trySet(figmaNode, 'layoutGrow', 0);
    trySet(figmaNode, 'layoutAlign', 'INHERIT');
  }

  const minWidth = numberOr(layoutElement.minWidth, -1);
  const minHeight = numberOr(layoutElement.minHeight, -1);
  if (minWidth >= 0) {
    trySet(figmaNode, 'minWidth', minWidth);
  }
  if (minHeight >= 0) {
    trySet(figmaNode, 'minHeight', minHeight);
  }

  resizeNode(figmaNode, width, height);
}

function setLayoutSizing(figmaNode, axis, mode) {
  const value = mode === 'FILL' ? 'FILL' : mode === 'HUG' ? 'HUG' : 'FIXED';
  if (axis === 'horizontal') {
    trySet(figmaNode, 'layoutSizingHorizontal', value);
    trySet(figmaNode, 'layoutGrow', value === 'FILL' ? 1 : 0);
  } else {
    trySet(figmaNode, 'layoutSizingVertical', value);
    if (value === 'FILL') {
      trySet(figmaNode, 'layoutAlign', 'STRETCH');
    }
  }
}

function setAbsoluteLayoutPositioning(figmaNode) {
  trySet(figmaNode, 'layoutPositioning', 'ABSOLUTE');
}

function mapFitToSizing(value) {
  const fit = String(value || 'Unconstrained');
  return fit === 'PreferredSize' || fit === 'MinSize' ? 'HUG' : 'FIXED';
}

function mapFitToAutoLayoutSizing(value) {
  return mapFitToSizing(value) === 'HUG' ? 'AUTO' : 'FIXED';
}

function getEnabledLayoutGroup(node) {
  if (!node || !node.layoutGroup || node.layoutGroup.enabled === false) {
    return null;
  }
  return node.layoutGroup;
}

function isGridLayoutGroup(layoutGroup) {
  return String(layoutGroup && layoutGroup.componentType || '') === 'GridLayoutGroup';
}

function isManagedByParentLayout(parentNode, node) {
  return !!getEnabledLayoutGroup(parentNode) && !isIgnoredByParentLayout(parentNode, node);
}

function isIgnoredByParentLayout(parentNode, node) {
  return !!getEnabledLayoutGroup(parentNode) &&
    !!node &&
    !!node.layoutElement &&
    node.layoutElement.enabled !== false &&
    node.layoutElement.ignoreLayout === true;
}

function resizeNode(figmaNode, width, height) {
  if (typeof figmaNode.resize !== 'function') {
    return;
  }

  figmaNode.resize(Math.max(1, width), Math.max(1, height));
}

function trySet(target, key, value) {
  try {
    target[key] = value;
  } catch (error) {
    // Some Figma editor versions do not expose newer auto-layout fields.
  }
}

function getNodeSize(node, parentSize) {
  const rt = node.rectTransform || {};
  const rect = rt.rect || {};
  const sizeDelta = rt.sizeDelta || {};
  const anchorMin = rt.anchorMin || { x: 0.5, y: 0.5 };
  const anchorMax = rt.anchorMax || { x: 0.5, y: 0.5 };
  let width = positiveNumber(rect.width) || positiveNumber(sizeDelta.x) || 1;
  let height = positiveNumber(rect.height) || positiveNumber(sizeDelta.y) || 1;

  if (parentSize) {
    const anchorWidth = Math.abs(numberOr(anchorMax.x, 0.5) - numberOr(anchorMin.x, 0.5));
    const anchorHeight = Math.abs(numberOr(anchorMax.y, 0.5) - numberOr(anchorMin.y, 0.5));
    if (anchorWidth > 0.0001) {
      width = Math.max(1, parentSize.width * anchorWidth + numberOr(sizeDelta.x, 0));
    }
    if (anchorHeight > 0.0001) {
      height = Math.max(1, parentSize.height * anchorHeight + numberOr(sizeDelta.y, 0));
    }
  }

  return { width, height };
}

function getNodePosition(node, parentWidth, parentHeight, width, height) {
  const rt = node.rectTransform || {};
  const anchorMin = rt.anchorMin || { x: 0.5, y: 0.5 };
  const anchorMax = rt.anchorMax || { x: 0.5, y: 0.5 };
  const anchored = rt.anchoredPosition || { x: 0, y: 0 };
  const pivot = rt.pivot || { x: 0.5, y: 0.5 };
  const pivotX = numberOr(pivot.x, 0.5);
  const pivotY = numberOr(pivot.y, 0.5);
  const anchorX = parentWidth * lerp(numberOr(anchorMin.x, 0.5), numberOr(anchorMax.x, 0.5), pivotX);
  const anchorYFromBottom = parentHeight * lerp(numberOr(anchorMin.y, 0.5), numberOr(anchorMax.y, 0.5), pivotY);

  return {
    x: anchorX + numberOr(anchored.x, 0) - width * pivotX,
    y: parentHeight - anchorYFromBottom - numberOr(anchored.y, 0) - height * (1 - pivotY)
  };
}

function applyUnityTransform(figmaNode, node, parentWidth, parentHeight, width, height) {
  const rt = node.rectTransform || {};
  const pivot = rt.pivot || { x: 0.5, y: 0.5 };
  const pivotX = numberOr(pivot.x, 0.5);
  const pivotY = numberOr(pivot.y, 0.5);
  const pivotPosition = getUnityPivotPosition(node, parentWidth, parentHeight);
  const localScale = rt.localScale || { x: 1, y: 1, z: 1 };
  const signX = numberOr(localScale.x, 1) < 0 ? -1 : 1;
  const signY = numberOr(localScale.y, 1) < 0 ? -1 : 1;
  const radians = -normalizeRotation(rt.localEulerAngles ? rt.localEulerAngles.z || 0 : 0) * Math.PI / 180;
  const cos = Math.cos(radians);
  const sin = Math.sin(radians);
  const a = cos * signX;
  const b = sin * signX;
  const c = -sin * signY;
  const d = cos * signY;
  const localPivotX = width * pivotX;
  const localPivotY = height * (1 - pivotY);
  const tx = pivotPosition.x - (a * localPivotX + c * localPivotY);
  const ty = pivotPosition.y - (b * localPivotX + d * localPivotY);

  try {
    figmaNode.relativeTransform = [[a, c, tx], [b, d, ty]];
  } catch (error) {
    const position = getNodePosition(node, parentWidth, parentHeight, width, height);
    figmaNode.x = position.x;
    figmaNode.y = position.y;
    figmaNode.rotation = -normalizeRotation(rt.localEulerAngles ? rt.localEulerAngles.z || 0 : 0);
  }
}

function getUnityPivotPosition(node, parentWidth, parentHeight) {
  const rt = node.rectTransform || {};
  const anchorMin = rt.anchorMin || { x: 0.5, y: 0.5 };
  const anchorMax = rt.anchorMax || { x: 0.5, y: 0.5 };
  const anchored = rt.anchoredPosition || { x: 0, y: 0 };
  const pivot = rt.pivot || { x: 0.5, y: 0.5 };
  const pivotX = numberOr(pivot.x, 0.5);
  const pivotY = numberOr(pivot.y, 0.5);
  const anchorX = parentWidth * lerp(numberOr(anchorMin.x, 0.5), numberOr(anchorMax.x, 0.5), pivotX);
  const anchorYFromBottom = parentHeight * lerp(numberOr(anchorMin.y, 0.5), numberOr(anchorMax.y, 0.5), pivotY);
  return {
    x: anchorX + numberOr(anchored.x, 0),
    y: parentHeight - anchorYFromBottom - numberOr(anchored.y, 0)
  };
}

function applyConstraints(frame, node) {
  const rt = node.rectTransform || {};
  const anchorMin = rt.anchorMin || { x: 0.5, y: 0.5 };
  const anchorMax = rt.anchorMax || { x: 0.5, y: 0.5 };
  frame.constraints = {
    horizontal: mapHorizontalConstraint(numberOr(anchorMin.x, 0.5), numberOr(anchorMax.x, 0.5)),
    vertical: mapVerticalConstraint(numberOr(anchorMin.y, 0.5), numberOr(anchorMax.y, 0.5))
  };
}

function mapHorizontalConstraint(min, max) {
  if (nearly(min, 0) && nearly(max, 1)) return 'STRETCH';
  if (!nearly(min, max)) return 'SCALE';
  if (nearly(min, 0)) return 'MIN';
  if (nearly(min, 1)) return 'MAX';
  return 'CENTER';
}

function mapVerticalConstraint(min, max) {
  if (nearly(min, 0) && nearly(max, 1)) return 'STRETCH';
  if (!nearly(min, max)) return 'SCALE';
  if (nearly(min, 1)) return 'MIN';
  if (nearly(min, 0)) return 'MAX';
  return 'CENTER';
}

function setBridgeNodePluginData(figmaNode, node, fillMetadata) {
  const graphics = fillMetadata && fillMetadata.graphics ? fillMetadata.graphics : [];
  const nodeData = {
    path: node.path || '',
    localId: node.localId || 0,
    activeSelf: node.activeSelf !== false,
    rectTransform: node.rectTransform || null,
    prefabReference: node.prefabReference || null,
    layoutGroup: node.layoutGroup || null,
    layoutElement: node.layoutElement || null,
    contentSizeFitter: node.contentSizeFitter || null
  };

  if (graphics.length > 0) {
    nodeData.graphics = graphics;
  }

  setBridgePluginData(figmaNode, 'figmaBridgeNode', nodeData);

  if (graphics.length > 0) {
    setBridgePluginData(figmaNode, 'figmaBridgeGraphics', graphics);
  }

  if (fillMetadata && fillMetadata.imageSource) {
    setBridgePluginData(figmaNode, 'figmaBridgeImageSource', fillMetadata.imageSource);
  }

  if (node.layoutGroup) {
    setBridgePluginData(figmaNode, 'figmaBridgeLayoutGroup', node.layoutGroup);
  }

  if (node.layoutElement) {
    setBridgePluginData(figmaNode, 'figmaBridgeLayoutElement', node.layoutElement);
  }

  if (node.contentSizeFitter) {
    setBridgePluginData(figmaNode, 'figmaBridgeContentSizeFitter', node.contentSizeFitter);
  }
}

function applyFills(frame, node, imageMap, size) {
  const graphics = (node.graphics || []).filter(graphic => {
    const type = String(graphic.componentType || '').toLowerCase();
    return graphic.enabled !== false &&
      type.indexOf('text') < 0 &&
      type.indexOf('tmp') < 0 &&
      type.indexOf('raycast') < 0;
  });
  const metadata = buildGraphicsPluginData(graphics);

  if (graphics.length === 0) {
    frame.fills = [];
    return metadata;
  }

  const graphic = graphics[graphics.length - 1];
  const color = parseColor(graphic.color);
  const sprite = graphic.sprite;

  if (sprite && sprite.imageFile && imageMap[sprite.imageFile]) {
    const imageHash = resolveImageHash(imageMap[sprite.imageFile]);
    frame.fills = [{
      type: 'IMAGE',
      scaleMode: 'FILL',
      imageHash: imageHash,
      opacity: color.a
    }];
    metadata.imageSource = buildImageSourcePluginData(graphic, sprite.imageFile, imageHash);
    markImportedImage(metadata.graphics, graphic, sprite.imageFile, imageHash);
    return metadata;
  }

  if (color.a > 0) {
    frame.fills = [{
      type: 'SOLID',
      color: { r: color.r, g: color.g, b: color.b },
      opacity: color.a
    }];
  } else {
    frame.fills = [];
  }
  return metadata;
}

function buildGraphicsPluginData(graphics) {
  const output = [];
  for (let i = 0; i < graphics.length; i++) {
    const graphic = graphics[i];
    const sprite = graphic.sprite ? normalizeSpriteSource(graphic.sprite) : null;
    if (!sprite && !graphic.materialGuid && !graphic.materialPath) {
      continue;
    }

    output.push({
      index: i,
      componentType: graphic.componentType || '',
      enabled: graphic.enabled !== false,
      color: graphic.color || '',
      materialGuid: graphic.materialGuid || '',
      materialLocalId: graphic.materialLocalId || 0,
      materialPath: graphic.materialPath || '',
      imageType: graphic.imageType || '',
      preserveAspect: graphic.preserveAspect === true,
      fillMethod: graphic.fillMethod || '',
      fillAmount: numberOr(graphic.fillAmount, 1),
      sprite: sprite,
      nineSlice: normalizeNineSliceSource(graphic.nineSlice)
    });
  }
  return { graphics: output };
}

function markImportedImage(graphicsMetadata, sourceGraphic, imageFile, imageHash) {
  if (!graphicsMetadata || graphicsMetadata.length === 0) {
    return;
  }

  for (let i = graphicsMetadata.length - 1; i >= 0; i--) {
    const item = graphicsMetadata[i];
    if (item.sprite && sourceGraphic.sprite &&
      item.sprite.guid === (sourceGraphic.sprite.guid || '') &&
      item.sprite.localId === (sourceGraphic.sprite.localId || 0)) {
      item.importedImage = {
        imageFile: imageFile || '',
        imageHash: imageHash || ''
      };
      return;
    }
  }
}

function buildImageSourcePluginData(graphic, imageFile, imageHash, pieceName) {
  return {
    componentType: graphic.componentType || '',
    imageType: graphic.imageType || '',
    preserveAspect: graphic.preserveAspect === true,
    fillMethod: graphic.fillMethod || '',
    fillAmount: numberOr(graphic.fillAmount, 1),
    imageFile: imageFile || '',
    importedImageHash: imageHash || '',
    pieceName: pieceName || '',
    sprite: graphic.sprite ? normalizeSpriteSource(graphic.sprite) : null,
    nineSlice: normalizeNineSliceSource(graphic.nineSlice)
  };
}

function normalizeSpriteSource(sprite) {
  if (!sprite) {
    return null;
  }

  return {
    name: sprite.name || '',
    imageFile: sprite.imageFile || '',
    assetPath: sprite.assetPath || '',
    guid: sprite.guid || '',
    localId: sprite.localId || 0,
    rect: sprite.rect || null,
    border: sprite.border || null,
    pixelsPerUnit: numberOr(sprite.pixelsPerUnit, 100)
  };
}

function normalizeNineSliceSource(nineSlice) {
  if (!nineSlice || nineSlice.enabled === false) {
    return null;
  }

  return {
    enabled: nineSlice.enabled !== false,
    left: numberOr(nineSlice.left, 0),
    right: numberOr(nineSlice.right, 0),
    top: numberOr(nineSlice.top, 0),
    bottom: numberOr(nineSlice.bottom, 0),
    sourceWidth: numberOr(nineSlice.sourceWidth, 0),
    sourceHeight: numberOr(nineSlice.sourceHeight, 0)
  };
}

function createNineSliceLayers(parent, nineSlice, imageMap, size, sourceGraphic) {
  const width = size.width;
  const height = size.height;
  const left = Math.min(numberOr(nineSlice.left, 0), width / 2);
  const right = Math.min(numberOr(nineSlice.right, 0), Math.max(0, width - left));
  const top = Math.min(numberOr(nineSlice.top, 0), height / 2);
  const bottom = Math.min(numberOr(nineSlice.bottom, 0), Math.max(0, height - top));
  const centerWidth = Math.max(0, width - left - right);
  const centerHeight = Math.max(0, height - top - bottom);

  const pieces = [
    ['topLeft', nineSlice.topLeftImage, 0, 0, left, top],
    ['top', nineSlice.topImage, left, 0, centerWidth, top],
    ['topRight', nineSlice.topRightImage, width - right, 0, right, top],
    ['left', nineSlice.leftImage, 0, top, left, centerHeight],
    ['center', nineSlice.centerImage, left, top, centerWidth, centerHeight],
    ['right', nineSlice.rightImage, width - right, top, right, centerHeight],
    ['bottomLeft', nineSlice.bottomLeftImage, 0, height - bottom, left, bottom],
    ['bottom', nineSlice.bottomImage, left, height - bottom, centerWidth, bottom],
    ['bottomRight', nineSlice.bottomRightImage, width - right, height - bottom, right, bottom]
  ];

  for (const piece of pieces) {
    const name = piece[0];
    const imageFile = piece[1];
    const x = piece[2];
    const y = piece[3];
    const w = piece[4];
    const h = piece[5];
    if (!imageFile || !imageMap[imageFile] || w <= 0 || h <= 0) {
      continue;
    }

    const imageHash = resolveImageHash(imageMap[imageFile]);
    const rect = figma.createRectangle();
    rect.name = `_9_${name}`;
    parent.appendChild(rect);
    rect.resize(Math.max(1, w), Math.max(1, h));
    rect.x = x;
    rect.y = y;
    rect.fills = [{
      type: 'IMAGE',
      scaleMode: 'FILL',
      imageHash: imageHash
    }];
    if (sourceGraphic) {
      setBridgePluginData(rect, 'figmaBridgeImageSource', buildImageSourcePluginData(sourceGraphic, imageFile, imageHash, name));
    }
  }
}

function resolveImageHash(imagePayload) {
  if (typeof imagePayload === 'string') {
    return imagePayload;
  }

  const image = figma.createImage(Uint8Array.from(imagePayload));
  return image.hash;
}

async function createTextLayer(parent, textInfo, width, height) {
  const fontName = await loadFontForText(textInfo);
  const text = figma.createText();
  text.name = `${parent.name}_text`;
  text.visible = textInfo.enabled !== false;
  text.fontName = fontName;
  text.characters = textInfo.text || '';
  text.fontSize = mapUnityFontSizeToFigma(textInfo.fontSize);
  text.textAutoResize = 'NONE';
  text.resize(Math.max(1, width), Math.max(1, height));
  parent.appendChild(text);
  text.x = 0;
  text.y = 0;

  const color = parseColor(textInfo.color);
  text.fills = [{
    type: 'SOLID',
    color: { r: color.r, g: color.g, b: color.b },
    opacity: color.a
  }];

  applyTextAlignment(text, textInfo.alignment);
  setBridgePluginData(text, 'figmaBridgeText', {
    componentType: textInfo.componentType || '',
    enabled: textInfo.enabled !== false,
    text: textInfo.text || '',
    color: textInfo.color || '',
    fontSize: textInfo.fontSize || 0,
    figmaFontSize: mapUnityFontSizeToFigma(textInfo.fontSize),
    fontStyle: textInfo.fontStyle || '',
    alignment: textInfo.alignment || '',
    fontName: textInfo.fontName || '',
    figmaFontName: textInfo.figmaFontName || '',
    fontPath: textInfo.fontPath || '',
    fontGuid: textInfo.fontGuid || '',
    fontLocalId: textInfo.fontLocalId || 0,
    raycastTarget: textInfo.raycastTarget === true
  });
}

function exportSelectionForUnity() {
  const selection = figma.currentPage.selection || [];
  if (selection.length !== 1) {
    throw new Error('Select exactly one imported Figma Bridge root node before exporting for Unity.');
  }

  return exportRootForUnity(selection[0]);
}

function exportRootForUnity(root) {
  const source = readPluginJson(root, 'figmaBridgeSource') || {};
  if (!source.prefabPath && !source.prefabGuid) {
    throw new Error('The node does not have figmaBridgeSource plugin data. Select or import a Figma Bridge frame/component root.');
  }

  return {
    schemaVersion: '1.0',
    exporter: 'Unity Figma Bridge Figma Plugin',
    exportedAt: new Date().toISOString(),
    source: source,
    root: exportFigmaNode(root)
  };
}

function exportFigmaNode(node) {
  const bridgeNode = readPluginJson(node, 'figmaBridgeNode') || {};
  const graphics = readPluginJson(node, 'figmaBridgeGraphics') || bridgeNode.graphics || [];
  const imageSource = readPluginJson(node, 'figmaBridgeImageSource') || null;
  const layoutGroup = readPluginJson(node, 'figmaBridgeLayoutGroup') || bridgeNode.layoutGroup || null;
  const layoutElement = readPluginJson(node, 'figmaBridgeLayoutElement') || bridgeNode.layoutElement || null;
  const contentSizeFitter = readPluginJson(node, 'figmaBridgeContentSizeFitter') || bridgeNode.contentSizeFitter || null;
  const children = [];
  const textLayers = [];

  if ('children' in node) {
    for (const child of node.children) {
      if (child.type === 'TEXT') {
        textLayers.push(exportTextLayer(child));
      } else if (readPluginJson(child, 'figmaBridgeNode')) {
        children.push(exportFigmaNode(child));
      }
    }
  }

  return {
    name: node.name || '',
    type: node.type || '',
    visible: node.visible !== false,
    width: numberOr(node.width, 0),
    height: numberOr(node.height, 0),
    x: numberOr(node.x, 0),
    y: numberOr(node.y, 0),
    rotation: numberOr(node.rotation, 0),
    currentImageHash: getPrimaryImageHash(node),
    bridgeNode: bridgeNode,
    graphics: graphics,
    imageSource: imageSource,
    layoutGroup: layoutGroup,
    layoutElement: layoutElement,
    contentSizeFitter: contentSizeFitter,
    textLayers: textLayers,
    children: children
  };
}

function exportTextLayer(textNode) {
  const source = readPluginJson(textNode, 'figmaBridgeText') || {};
  const fill = Array.isArray(textNode.fills) && textNode.fills.length > 0 ? textNode.fills[0] : null;
  return {
    name: textNode.name || '',
    visible: textNode.visible !== false,
    characters: textNode.characters || '',
    fontSize: numberOr(textNode.fontSize, 0),
    source: source,
    color: fill && fill.type === 'SOLID' ? {
      r: numberOr(fill.color && fill.color.r, 0),
      g: numberOr(fill.color && fill.color.g, 0),
      b: numberOr(fill.color && fill.color.b, 0),
      a: numberOr(fill.opacity, 1)
    } : null
  };
}

function getPrimaryImageHash(node) {
  if (!Array.isArray(node.fills)) {
    return '';
  }

  for (const fill of node.fills) {
    if (fill && fill.type === 'IMAGE' && fill.imageHash) {
      return fill.imageHash;
    }
  }
  return '';
}

function readPluginJson(node, key) {
  if (!node) {
    return null;
  }

  let raw = '';
  if (typeof node.getSharedPluginData === 'function') {
    raw = node.getSharedPluginData(BRIDGE_NAMESPACE, key);
  }

  if (!raw && typeof node.getPluginData === 'function') {
    raw = node.getPluginData(key);
  }

  if (!raw) {
    return null;
  }

  try {
    return JSON.parse(raw);
  } catch (error) {
    return null;
  }
}

function setBridgePluginData(node, key, value) {
  if (!node) {
    return;
  }

  const serialized = JSON.stringify(value);
  if (typeof node.setSharedPluginData === 'function') {
    node.setSharedPluginData(BRIDGE_NAMESPACE, key, serialized);
    return;
  }

  if (typeof node.setPluginData === 'function') {
    node.setPluginData(key, serialized);
  }
}

async function loadFontForText(textInfo) {
  const family = textInfo.figmaFontName || mapUnityFontToFigma(textInfo.fontName) || DEFAULT_FONT.family;
  const requested = await resolveAvailableFont(family);
  const key = `${requested.family}///${requested.style}`;
  if (loadedFonts[key]) {
    return requested;
  }

  try {
    await figma.loadFontAsync(requested);
    loadedFonts[key] = true;
    return requested;
  } catch (error) {
    const fallbackKey = `${DEFAULT_FONT.family}///${DEFAULT_FONT.style}`;
    if (!loadedFonts[fallbackKey]) {
      await figma.loadFontAsync(DEFAULT_FONT);
      loadedFonts[fallbackKey] = true;
    }
    return DEFAULT_FONT;
  }
}

async function resolveAvailableFont(family) {
  let fonts = [];
  try {
    fonts = await getAvailableFonts();
  } catch (error) {
    return { family, style: 'Regular' };
  }

  const exact = fonts.filter(font => font.fontName.family === family);
  if (exact.length > 0) {
    const regular = exact.find(font => /regular|normal/i.test(font.fontName.style));
    return (regular || exact[0]).fontName;
  }

  const fallback = fonts.find(font => font.fontName.family === DEFAULT_FONT.family && font.fontName.style === DEFAULT_FONT.style);
  return fallback ? fallback.fontName : DEFAULT_FONT;
}

async function getAvailableFonts() {
  if (!availableFontsPromise) {
    availableFontsPromise = figma.listAvailableFontsAsync();
  }
  return await availableFontsPromise;
}

function mapUnityFontToFigma(fontName) {
  const value = String(fontName || '').toLowerCase();
  if (value === 'uifont') {
    return 'uifont_zh-Hans';
  }
  if (value === 'uifont_num') {
    return 'uifont_title';
  }
  if (value === 'uifont_title' || value === 'uifont_title_special' || value === 'uifont_title+special') {
    return 'uifont_title_zh-Hans';
  }
  return fontName || '';
}

function mapUnityFontSizeToFigma(fontSize) {
  const size = positiveNumber(fontSize) || 14;
  return Math.max(1, size);
}

function applyTextAlignment(text, alignment) {
  const value = String(alignment || '').toLowerCase();
  if (value.indexOf('left') >= 0) {
    text.textAlignHorizontal = 'LEFT';
  } else if (value.indexOf('right') >= 0) {
    text.textAlignHorizontal = 'RIGHT';
  } else {
    text.textAlignHorizontal = 'CENTER';
  }

  if (value.indexOf('upper') >= 0 || value.indexOf('top') >= 0) {
    text.textAlignVertical = 'TOP';
  } else if (value.indexOf('lower') >= 0 || value.indexOf('bottom') >= 0) {
    text.textAlignVertical = 'BOTTOM';
  } else {
    text.textAlignVertical = 'CENTER';
  }
}

function parseColor(value) {
  const text = String(value || '#00000000').replace('#', '');
  const r = parseInt(text.slice(0, 2) || '00', 16) / 255;
  const g = parseInt(text.slice(2, 4) || '00', 16) / 255;
  const b = parseInt(text.slice(4, 6) || '00', 16) / 255;
  const a = text.length >= 8 ? parseInt(text.slice(6, 8), 16) / 255 : 1;
  return { r, g, b, a };
}

function positiveNumber(value) {
  const number = Math.abs(Number(value || 0));
  return Number.isFinite(number) && number > 0 ? number : 0;
}

function numberOr(value, fallback) {
  const number = Number(value);
  return Number.isFinite(number) ? number : fallback;
}

function lerp(a, b, t) {
  return a + (b - a) * t;
}

function nearly(a, b) {
  return Math.abs(a - b) < 0.0001;
}

function normalizeRotation(value) {
  let number = Number(value || 0);
  while (number > 180) number -= 360;
  while (number < -180) number += 360;
  return number;
}
