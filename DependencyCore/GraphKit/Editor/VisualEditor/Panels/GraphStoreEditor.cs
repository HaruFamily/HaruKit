namespace HaruFamily.DependencyCore.GraphKit.Editor
{
using System;
using System.Collections;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

/// <summary>
/// 值庫的 Inspector，畫成兩層字典：型別 →（Key → 值）。
/// 上半是預放值（會存檔，可直接把資產拖進清單），下半唯讀顯示執行中寫入的值（不存檔）。
/// </summary>
// 值的輸入框交給 Unity 內建的 PropertyField 畫 Slot 的 _default 欄位：
// 清單的多選拖放、排序、Undo、存檔都是內建行為，不另外實作。
[CustomEditor(typeof(GraphStore))]
public sealed class GraphStoreEditor : Editor
{
    private const string DefaultFieldName = "_default";
    private const float RemoveWidth = 20f;

    private SerializedProperty presets;
    // 型別群組的收合狀態只跟著這個 Inspector，不存檔。
    private readonly HashSet<string> collapsed = new HashSet<string>();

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
        bool open = !collapsed.Contains(id);
        var addRect = new Rect(rect.xMax - 24f, rect.y + 2f, 22f, rect.height - 4f);
        if (canAdd && GUI.Button(addRect, new GUIContent("＋", "在這個型別加一格"), EditorStyles.miniButton)) add = true;
        var foldRect = new Rect(rect.x + 4f, rect.y + 2f, rect.width - 32f, rect.height - 4f);
        bool next = EditorGUI.Foldout(foldRect, open, new GUIContent($"{title}　（{count}）", tooltip), true, EditorStyles.foldout);
        if (next != open) { if (next) collapsed.Remove(id); else collapsed.Add(id); }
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
                {
                    using (new EditorGUILayout.HorizontalScope())
                    {
                        GUILayout.Space(12f);
                        // 清單每一項前面的「Element N」只需要窄窄一欄，其餘留給內容。
                        float labelWidth = EditorGUIUtility.labelWidth;
                        EditorGUIUtility.labelWidth = 72f;
                        using (new EditorGUILayout.VerticalScope())
                            EditorGUILayout.PropertyField(value, new GUIContent($"{value.arraySize} 項", "可以把資產從 Project 視窗拖到這一列上，一次加進清單"), true);
                        EditorGUIUtility.labelWidth = labelWidth;
                    }
                }
                else EditorGUILayout.PropertyField(value, GUIContent.none, true);
            }
            else DrawFallbackValue(store, preset);
            GUILayout.Space(2f);
        }
        bool remove = RemoveButton();
        EndRow(line);
        return remove;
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
