namespace HaruFamily.DependencyCore.GraphKit.Editor
{
using System;
using System.Collections;
using System.Collections.Generic;
using UnityEditor;
using UnityEditorInternal;
using UnityEngine;

/// <summary>
/// 值庫的 Inspector，畫成兩層字典：型別 →（Key → 值）。
/// 上半是預放值（會存檔，可直接把資產拖進清單），下半唯讀顯示執行中寫入的值（不存檔）。
/// </summary>
// 值的輸入框交給 Unity 內建的 PropertyField 畫 Slot 的 _default 欄位，Undo 與存檔是內建行為。
// 清單改用 ReorderableList 自己畫：內建清單每一項前面固定是「Element N」，窄欄裡會被擠成「Elem」。
[CustomEditor(typeof(GraphStore))]
public sealed class GraphStoreEditor : Editor
{
    private const string DefaultFieldName = "_default";
    private const float RemoveWidth = 20f;

    private SerializedProperty presets;
    // 型別群組與清單值的收合狀態存在 SessionState（同一次開編輯器內記得，不存檔）；預設展開。
    // 不能放在 Editor 的欄位：選取改變時 Unity 會重建 Inspector，連鎖定的 Inspector 也會，狀態就跟著重置。
    private bool IsCollapsed(string id) => SessionState.GetBool(CollapseKey(id), false);
    private void SetCollapsed(string id, bool value)
    {
        if (value) SessionState.SetBool(CollapseKey(id), true);
        else SessionState.EraseBool(CollapseKey(id));
    }
    private string CollapseKey(string id) => $"HaruFamily.GraphStoreEditor.{target.GetInstanceID()}.{id}";
    // 每個清單值一個 ReorderableList，以欄位路徑為鍵；刪掉一格後路徑會對到下一格，所以每次畫之前都重新指定欄位。
    private readonly Dictionary<string, ReorderableList> lists = new Dictionary<string, ReorderableList>();

    private static Color HeaderColor => EditorGUIUtility.isProSkin ? new Color(0.17f, 0.17f, 0.17f) : new Color(0.72f, 0.72f, 0.72f);
    private static Color ColumnColor => EditorGUIUtility.isProSkin ? new Color(0.20f, 0.20f, 0.20f) : new Color(0.78f, 0.78f, 0.78f);
    private static Color AltRowColor => EditorGUIUtility.isProSkin ? new Color(1f, 1f, 1f, 0.035f) : new Color(0f, 0f, 0f, 0.05f);
    private static Color LineColor => EditorGUIUtility.isProSkin ? new Color(0f, 0f, 0f, 0.35f) : new Color(0f, 0f, 0f, 0.2f);

    private static float KeyWidth => Mathf.Clamp(EditorGUIUtility.currentViewWidth * 0.32f, 90f, 260f);

    private void OnEnable() => presets = serializedObject.FindProperty("_presets");

    // 下半部顯示執行期的值，圖一寫入就要跟著更新。
    public override bool RequiresConstantRepaint() => true;

    public override void OnInspectorGUI()
    {
        var store = (GraphStore)target;
        serializedObject.Update();

        // 依型別分組，組的順序＝該型別第一次出現的順序。
        var order = new List<Type>();
        var groups = new Dictionary<Type, List<int>>();
        var missing = new List<int>();
        for (int i = 0; i < presets.arraySize; i++)
        {
            Type family = i < store.Presets.Count ? store.Presets[i]?.FamilyType : null;
            if (family == null) { missing.Add(i); continue; }
            if (!groups.TryGetValue(family, out List<int> rows)) { groups.Add(family, rows = new List<int>()); order.Add(family); }
            rows.Add(i);
        }

        EditorGUILayout.LabelField(new GUIContent("預先放好的值", "會存檔。圖裡的 Property 指定這個值庫、同型別、同 Key，在被寫入之前讀到的就是這裡的值（副本，圖改不到這裡）。"), EditorStyles.boldLabel);

        int remove = -1;
        Type addTo = null;
        foreach (Type family in order)
        {
            string name = HGReflect.SlotKindName(family);
            if (!GroupHeader(family.FullName, name, groups[family].Count, family.FullName, true, out bool add)) continue;
            if (add) addTo = family;
            ColumnHeader();
            var seen = new HashSet<string>(StringComparer.Ordinal);
            int row = 0;
            foreach (int index in groups[family])
                if (PresetRow(store, index, row++, seen)) remove = index;
            GroupEnd();
        }

        if (missing.Count > 0 && GroupHeader("?", "型別遺失", missing.Count, "這些格子的型別已經不存在，只能移除。", false, out _))
        {
            int row = 0;
            foreach (int index in missing)
            {
                Rect line = BeginRow(row++);
                EditorGUILayout.LabelField(presets.GetArrayElementAtIndex(index).FindPropertyRelative("_key").stringValue);
                if (RemoveButton()) remove = index;
                EndRow(line);
            }
            GroupEnd();
        }

        if (presets.arraySize == 0)
            EditorGUILayout.LabelField("還沒有內容。按下面的按鈕選一種型別開始。", EditorStyles.miniLabel);

        if (remove >= 0) presets.DeleteArrayElementAtIndex(remove);
        serializedObject.ApplyModifiedProperties();

        if (addTo != null) AddPreset(store, addTo);
        Rect button = GUILayoutUtility.GetRect(new GUIContent("＋ 新增型別"), EditorStyles.miniButton);
        if (EditorGUI.DropdownButton(button, new GUIContent("＋ 新增型別", "加一種型別，並建立它的第一格"), FocusType.Keyboard, EditorStyles.miniButton))
            ShowAddMenu(store, button);

        EditorGUILayout.Space(12f);
        DrawRuntimeValues(store);
    }

    // ===== 表格零件 =====

    /// <summary>型別群組的標題列；回傳是否展開。</summary>
    private bool GroupHeader(string id, string title, int count, string tooltip, bool canAdd, out bool add)
    {
        add = false;
        EditorGUILayout.Space(2f);
        Rect rect = GUILayoutUtility.GetRect(0f, 22f, GUILayout.ExpandWidth(true));
        if (Event.current.type == EventType.Repaint) EditorGUI.DrawRect(rect, HeaderColor);
        bool open = !IsCollapsed(id);
        var addRect = new Rect(rect.xMax - 24f, rect.y + 2f, 22f, rect.height - 4f);
        if (canAdd && GUI.Button(addRect, new GUIContent("＋", "在這個型別加一格"), EditorStyles.miniButton)) add = true;
        var foldRect = new Rect(rect.x + 4f, rect.y + 2f, rect.width - 32f, rect.height - 4f);
        bool next = EditorGUI.Foldout(foldRect, open, new GUIContent($"{title}　（{count}）", tooltip), true, EditorStyles.foldout);
        if (next != open) SetCollapsed(id, !next);
        return next;
    }

    private static void ColumnHeader()
    {
        Rect rect = GUILayoutUtility.GetRect(0f, 16f, GUILayout.ExpandWidth(true));
        if (Event.current.type != EventType.Repaint) return;
        EditorGUI.DrawRect(rect, ColumnColor);
        GUI.Label(new Rect(rect.x + 6f, rect.y, KeyWidth, rect.height), "Key", EditorStyles.miniLabel);
        GUI.Label(new Rect(rect.x + 6f + KeyWidth + 8f, rect.y, 120f, rect.height), "值", EditorStyles.miniLabel);
        EditorGUI.DrawRect(new Rect(rect.x + KeyWidth + 9f, rect.y, 1f, rect.height), LineColor);
    }

    private static Rect BeginRow(int row)
    {
        Rect rect = EditorGUILayout.BeginHorizontal();
        if (Event.current.type == EventType.Repaint)
        {
            if ((row & 1) == 1) EditorGUI.DrawRect(rect, AltRowColor);
            EditorGUI.DrawRect(new Rect(rect.x + KeyWidth + 9f, rect.y, 1f, rect.height), LineColor);
        }
        GUILayout.Space(4f);
        return rect;
    }

    private static void EndRow(Rect rect)
    {
        EditorGUILayout.EndHorizontal();
        if (Event.current.type == EventType.Repaint) EditorGUI.DrawRect(new Rect(rect.x, rect.yMax, rect.width, 1f), LineColor);
        GUILayout.Space(1f);
    }

    private static void GroupEnd() => EditorGUILayout.Space(2f);

    private static bool RemoveButton()
        => GUILayout.Button(new GUIContent("✕", "移除這一格"), EditorStyles.miniButton, GUILayout.Width(RemoveWidth));

    // ===== 預放值 =====

    /// <summary>畫一格（Key｜值｜移除）；回傳是否按了移除。</summary>
    private bool PresetRow(GraphStore store, int index, int row, HashSet<string> seen)
    {
        GraphStorePreset preset = store.Presets[index];
        SerializedProperty element = presets.GetArrayElementAtIndex(index);
        SerializedProperty key = element.FindPropertyRelative("_key");
        SerializedProperty value = element.FindPropertyRelative("_slot").FindPropertyRelative(DefaultFieldName);
        bool duplicate = !seen.Add(preset.Key ?? "");

        Rect line = BeginRow(row);
        using (new EditorGUILayout.VerticalScope(GUILayout.Width(KeyWidth)))
        {
            GUILayout.Space(2f);
            Color old = GUI.color;
            if (duplicate) GUI.color = new Color(1f, 0.6f, 0.6f);
            EditorGUI.BeginChangeCheck();
            string edited = EditorGUILayout.DelayedTextField(key.stringValue, GUILayout.Width(KeyWidth));
            if (EditorGUI.EndChangeCheck() && !string.IsNullOrWhiteSpace(edited)) key.stringValue = edited.Trim();
            GUI.color = old;
            if (duplicate) EditorGUILayout.LabelField(new GUIContent("Key 重複", "同型別裡 Key 相同時，讀取只會用到最上面那一格。"), EditorStyles.miniLabel, GUILayout.Width(KeyWidth));
        }
        GUILayout.Space(10f);
        using (new EditorGUILayout.VerticalScope())
        {
            GUILayout.Space(2f);
            if (value != null)
            {
                // 清單的摺疊箭頭要留位置，否則會壓到分隔線。
                if (value.isArray && value.propertyType != SerializedPropertyType.String)
                    ListValue(value, ListElementType(preset.FamilyType));
                else EditorGUILayout.PropertyField(value, GUIContent.none, true);
            }
            else DrawFallbackValue(store, preset);
            GUILayout.Space(2f);
        }
        bool remove = RemoveButton();
        EndRow(line);
        return remove;
    }

    // ===== 清單值 =====

    private const float IndexWidth = 22f;

    /// <summary>
    /// 畫清單值：標題列可以收合；每一項前面只放序號；可拖曳排序，也可以把資產從 Project 視窗拖到清單上一次加進去
    /// （收起來時拖到標題列上）。
    /// </summary>
    private void ListValue(SerializedProperty value, Type elementType)
    {
        string foldId = "list:" + value.propertyPath;
        bool acceptsAssets = elementType != null && typeof(UnityEngine.Object).IsAssignableFrom(elementType);
        string title = $"{value.arraySize} 項" + (acceptsAssets ? "　可把資產拖到這裡加入" : "");

        if (IsCollapsed(foldId))
        {
            Rect header = GUILayoutUtility.GetRect(0f, 20f, GUILayout.ExpandWidth(true));
            if (Event.current.type == EventType.Repaint) ReorderableList.defaultBehaviours.DrawHeaderBackground(header);
            if (ListFoldout(header, false, title)) SetCollapsed(foldId, false);
            if (acceptsAssets) AcceptDrop(header, value, elementType);
            return;
        }

        if (!lists.TryGetValue(value.propertyPath, out ReorderableList list))
        {
            list = new ReorderableList(serializedObject, value, true, true, true, true)
            {
                headerHeight = 18f,
                footerHeight = 16f,
            };
            lists.Add(value.propertyPath, list);
        }
        list.serializedProperty = value;

        list.drawHeaderCallback = rect =>
        {
            if (!ListFoldout(rect, true, title)) SetCollapsed(foldId, true);
        };
        list.drawElementCallback = (rect, index, active, focused) =>
        {
            SerializedProperty item = value.GetArrayElementAtIndex(index);
            rect.y += 1f;
            var number = new Rect(rect.x, rect.y, IndexWidth, EditorGUIUtility.singleLineHeight);
            GUI.Label(number, (index + 1).ToString(), EditorStyles.miniLabel);
            var field = new Rect(rect.x + IndexWidth, rect.y, rect.width - IndexWidth, EditorGUI.GetPropertyHeight(item, true));
            EditorGUI.PropertyField(field, item, GUIContent.none, true);
        };
        list.elementHeightCallback = index => EditorGUI.GetPropertyHeight(value.GetArrayElementAtIndex(index), true) + 4f;
        list.drawNoneElementCallback = rect => EditorGUI.LabelField(rect, "（空）", EditorStyles.miniLabel);

        list.DoLayoutList();
        if (acceptsAssets) AcceptDrop(GUILayoutUtility.GetLastRect(), value, elementType);
    }

    /// <summary>清單標題的收合箭頭；整列都可以點。回傳點完之後是否展開。</summary>
    private static bool ListFoldout(Rect rect, bool open, string title)
    {
        // ReorderableList 的標題內容區從背景左緣往內縮 6px；收起時自己畫的背景比照，箭頭位置才不會跳。
        var foldRect = new Rect(rect.x + (open ? 10f : 16f), rect.y + 1f, rect.width - (open ? 10f : 16f), EditorGUIUtility.singleLineHeight);
        // 拖曳中不經過 Foldout：它會在拖曳停留時自動展開並吃掉事件，資產就放不進清單。拖曳事件不畫東西，略過不影響畫面。
        EventType type = Event.current.type;
        if (type == EventType.DragUpdated || type == EventType.DragPerform || type == EventType.DragExited) return open;
        return EditorGUI.Foldout(foldRect, open, new GUIContent(title, open ? "收起這個清單" : "展開這個清單"), true, EditorStyles.foldout);
    }

    /// <summary>把拖到清單上的資產加到尾端；只收資產檔裡、型別相符的物件（場景物件存不進資產）。</summary>
    private static void AcceptDrop(Rect area, SerializedProperty value, Type elementType)
    {
        Event e = Event.current;
        if ((e.type != EventType.DragUpdated && e.type != EventType.DragPerform) || !area.Contains(e.mousePosition)) return;

        var accepted = new List<UnityEngine.Object>();
        foreach (UnityEngine.Object dragged in DragAndDrop.objectReferences)
        {
            UnityEngine.Object match = MatchDropped(dragged, elementType);
            if (match != null) accepted.Add(match);
        }
        if (accepted.Count == 0) return;

        DragAndDrop.visualMode = DragAndDropVisualMode.Copy;
        if (e.type == EventType.DragPerform)
        {
            DragAndDrop.AcceptDrag();
            foreach (UnityEngine.Object asset in accepted)
            {
                int at = value.arraySize;
                value.InsertArrayElementAtIndex(at);
                value.GetArrayElementAtIndex(at).objectReferenceValue = asset;
            }
            GUI.changed = true;
        }
        e.Use();
    }

    private static UnityEngine.Object MatchDropped(UnityEngine.Object dragged, Type elementType)
    {
        if (dragged == null || !EditorUtility.IsPersistent(dragged)) return null;
        if (elementType.IsInstanceOfType(dragged)) return dragged;
        // 拖 Prefab 進「元件」清單時取 Prefab 根上的那個元件。
        if (dragged is GameObject go && typeof(Component).IsAssignableFrom(elementType)) return go.GetComponent(elementType);
        return null;
    }

    /// <summary>清單族的元素型別（List&lt;T&gt; 的 T、T[] 的 T）；不是清單回 null。</summary>
    private static Type ListElementType(Type slotType)
    {
        Type result = slotType == null ? null : HGReflect.ResultType(slotType);
        if (result == null) return null;
        if (result.IsArray) return result.GetElementType();
        if (result.IsGenericType && result.GetGenericTypeDefinition() == typeof(List<>)) return result.GetGenericArguments()[0];
        return null;
    }

    // Slot 沒有 _default 欄位（自訂的 Slot 基底）時，退回 GraphKit 的通用輸入框。
    private static void DrawFallbackValue(GraphStore store, GraphStorePreset preset)
    {
        Type type = preset.Slot.DefaultEditType;
        if (!HGValueField.CanDraw(type))
        {
            EditorGUILayout.LabelField(HGReflect.ResultTypeName(type) + " 不能在這裡編輯");
            return;
        }
        Rect rect = EditorGUILayout.GetControlRect();
        object before = preset.Slot.DefaultObject;
        object after = HGValueField.Draw(rect, type, before);
        if (Equals(before, after)) return;
        Undo.RecordObject(store, "修改值庫的預放值");
        preset.Slot.DefaultObject = after;
        EditorUtility.SetDirty(store);
    }

    private static void ShowAddMenu(GraphStore store, Rect button)
    {
        var kinds = new List<(Type resultType, Type slotType)>();
        foreach (Type type in TypeCache.GetTypesDerivedFrom<FormulaSlotBase>())
        {
            if (type.IsAbstract || type.IsGenericTypeDefinition || type.ContainsGenericParameters) continue;
            if (typeof(UnionSlotBase).IsAssignableFrom(type)) continue;
            if (!(type.IsPublic || type.IsNestedPublic)) continue;
            if (type.GetConstructor(Type.EmptyTypes) == null) continue;
            // 測試組件裡的示範型別不是使用者會選的。
            if (type.Assembly.GetName().Name.Contains("Tests")) continue;
            kinds.Add((null, type));
        }

        var menu = new GenericMenu();
        foreach (var (slotType, path) in HGTypeIndex.FormulaKindOptions(kinds))
        {
            Type captured = slotType;
            menu.AddItem(new GUIContent(path), false, () => AddPreset(store, captured));
        }
        if (kinds.Count == 0) menu.AddDisabledItem(new GUIContent("專案裡沒有可用的型別"));
        menu.DropDown(button);
    }

    private static void AddPreset(GraphStore store, Type slotType)
    {
        if (store == null) return;
        var slot = (FormulaSlotBase)Activator.CreateInstance(slotType);
        string baseName = HGReflect.SlotKindName(slotType);
        string key = baseName;
        for (int n = 2; store.TryGetPreset(slotType, key, out _); n++) key = baseName + n;
        Undo.RecordObject(store, "新增值庫的預放值");
        store.AddPreset(slot, key);
        EditorUtility.SetDirty(store);
    }

    // ===== 執行中寫入的值 =====

    private void DrawRuntimeValues(GraphStore store)
    {
        EditorGUILayout.LabelField(new GUIContent("執行中寫入的值", "圖或程式寫入的值，只留在記憶體、不存檔。這裡只能看。"), EditorStyles.boldLabel);

        var order = new List<Type>();
        var groups = new Dictionary<Type, List<(string key, object value)>>();
        foreach (var (family, key, value) in store.WrittenEntries)
        {
            if (!groups.TryGetValue(family, out var rows)) { groups.Add(family, rows = new List<(string, object)>()); order.Add(family); }
            rows.Add((key, value));
        }
        if (order.Count == 0)
        {
            EditorGUILayout.LabelField("目前沒有。圖執行並寫入之後會出現在這裡。", EditorStyles.miniLabel);
            return;
        }

        foreach (Type family in order)
        {
            if (!GroupHeader("runtime:" + family.FullName, HGReflect.SlotKindName(family), groups[family].Count, family.FullName, false, out _)) continue;
            ColumnHeader();
            int row = 0;
            foreach (var (key, value) in groups[family])
            {
                Rect line = BeginRow(row++);
                using (new EditorGUILayout.VerticalScope(GUILayout.Width(KeyWidth)))
                    EditorGUILayout.SelectableLabel(key, GUILayout.Height(EditorGUIUtility.singleLineHeight));
                GUILayout.Space(10f);
                using (new EditorGUILayout.VerticalScope())
                using (new EditorGUI.DisabledScope(true))
                    DrawReadOnly(value);
                EndRow(line);
            }
            GroupEnd();
        }
        if (GUILayout.Button(new GUIContent("清除執行中寫入的值", "回到預放值／Property 的初始內容；預放值不受影響"), EditorStyles.miniButton)) store.Clear();
    }

    private static void DrawReadOnly(object value)
    {
        const int MaxItems = 30;
        switch (value)
        {
            case null:
                EditorGUILayout.LabelField("null");
                break;
            case UnityEngine.Object asset:
                EditorGUILayout.ObjectField(asset, asset.GetType(), false);
                break;
            case string text:
                EditorGUILayout.LabelField(text);
                break;
            case IList list:
                EditorGUILayout.LabelField($"{list.Count} 項");
                for (int i = 0; i < list.Count && i < MaxItems; i++)
                {
                    object item = list[i];
                    if (item is UnityEngine.Object itemAsset && itemAsset != null) EditorGUILayout.ObjectField(itemAsset, itemAsset.GetType(), false);
                    else EditorGUILayout.LabelField(item == null || item.Equals(null) ? "（空）" : item.ToString());
                }
                if (list.Count > MaxItems) EditorGUILayout.LabelField($"…還有 {list.Count - MaxItems} 項");
                break;
            default:
                EditorGUILayout.LabelField(value.ToString());
                break;
        }
    }
}

}
