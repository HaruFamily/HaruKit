namespace HaruFamily.DependencyCore.GraphKit
{
using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 值庫：圖用來存放具名值的獨立資產。值以（族, Key）為鍵。
/// 執行中寫入的值只留在記憶體，不寫回資產檔；另外可以在 Inspector 預先放好一批值（預放值，會存檔），
/// 那一格還沒被寫入時讀到的就是預放值的副本。
/// 圖的 Property 定義指定一個值庫與 Key；多張圖指向同一個值庫、同一個（族, Key）就共用同一格，
/// 換一個值庫資產就換一組值。圖外的程式直接對值庫讀寫。
/// </summary>
// 執行期的值不序列化：Domain Reload、重新載入資產，或進入 Play Mode 之後回到未寫入（＝預放值或 Property 的初始內容）。
[CreateAssetMenu(menuName = "HaruFamily/Graph Store", fileName = "GraphStore")]
public class GraphStore : ScriptableObject
{
    private sealed class Entry
    {
        public object Value;
        // false＝只是讀取時落地的初始內容，還沒有人寫入過。
        public bool Written;
    }

    // 預放值：手動在 Inspector 放好的內容，跟著資產存檔。執行期只讀它的副本，不會被圖改到。
    [SerializeField] private List<GraphStorePreset> _presets = new List<GraphStorePreset>();

    [NonSerialized] private Dictionary<(Type, string), Entry> entries;

    /// <summary>預先放好的值，依 Inspector 上的順序。</summary>
    public IReadOnlyList<GraphStorePreset> Presets => _presets;

    /// <summary>找（族, Key）的預放值；同一格重複時取第一個。</summary>
    public bool TryGetPreset(Type family, string key, out GraphStorePreset preset)
    {
        foreach (GraphStorePreset item in _presets)
        {
            if (item?.FamilyType != family || !string.Equals(item.Key, key, StringComparison.Ordinal)) continue;
            preset = item;
            return true;
        }
        preset = null;
        return false;
    }

    /// <summary>新增一格預放值；值放在 <paramref name="slot"/> 的預設值上。呼叫端負責 Undo 與 SetDirty。</summary>
    public GraphStorePreset AddPreset(FormulaSlotBase slot, string key)
    {
        if (slot == null) throw new ArgumentNullException(nameof(slot));
        if (string.IsNullOrWhiteSpace(key)) throw new ArgumentException("值庫的 Key 不可為空。", nameof(key));
        var preset = new GraphStorePreset(key.Trim(), slot);
        _presets.Add(preset);
        DropUnwrittenEntries();
        return preset;
    }

    /// <summary>移除一格預放值。呼叫端負責 Undo 與 SetDirty。</summary>
    public bool RemovePreset(GraphStorePreset preset)
    {
        bool removed = _presets.Remove(preset);
        if (removed) DropUnwrittenEntries();
        return removed;
    }

    // 預放值改了之後，已經落地但還沒被寫入的副本是舊內容，丟掉讓下一次讀取重新取。寫入過的值不動。
    private void DropUnwrittenEntries()
    {
        if (entries == null || entries.Count == 0) return;
        var stale = new List<(Type, string)>();
        foreach (var pair in entries) if (!pair.Value.Written) stale.Add(pair.Key);
        foreach (var id in stale) entries.Remove(id);
    }

#if UNITY_EDITOR
    private void OnValidate() => DropUnwrittenEntries();
#endif

    private Dictionary<(Type, string), Entry> Entries => entries ??= new Dictionary<(Type, string), Entry>();

    private static (Type, string) KeyOf(Type family, string key)
    {
        if (family == null) throw new ArgumentNullException(nameof(family));
        if (string.IsNullOrEmpty(key)) throw new ArgumentException("值庫的 Key 不可為空。", nameof(key));
        return (family, key);
    }

    /// <summary>這一格有沒有被寫入過；只被讀過（拿到初始內容）不算。</summary>
    public bool IsWritten(Type family, string key)
        => Entries.TryGetValue(KeyOf(family, key), out Entry entry) && entry.Written;

    /// <summary>取這一格的值：寫入過的值，或預放值的副本。兩者都沒有回 false。</summary>
    public bool TryRead(Type family, string key, out object value)
    {
        if (Entries.TryGetValue(KeyOf(family, key), out Entry entry) && entry.Written)
        {
            value = entry.Value;
            return true;
        }
        if (TryGetPreset(family, key, out _))
        {
            value = Read(family, key, null);
            return true;
        }
        value = null;
        return false;
    }

    /// <summary>
    /// 取目前值。沒寫入過時把預放值（沒有預放值才用 <paramref name="initial"/>）深層複製一份放進這一格再回傳：
    /// 之後的讀取拿到同一份，原地修改（例如清單 Add）留得住，也不會改到定義上的初始內容。
    /// </summary>
    public object Read(Type family, string key, object initial)
    {
        var id = KeyOf(family, key);
        if (!Entries.TryGetValue(id, out Entry entry))
        {
            object source = TryGetPreset(family, key, out GraphStorePreset preset) ? preset.Value : initial;
            entry = new Entry { Value = GraphDeepCopy.Copy(source) };
            Entries.Add(id, entry);
        }
        return entry.Value;
    }

    /// <summary>替換這一格的值。只替換，不追加、不合併、不複製。</summary>
    public void Write(Type family, string key, object value)
    {
        var id = KeyOf(family, key);
        if (!Entries.TryGetValue(id, out Entry entry)) Entries.Add(id, entry = new Entry());
        entry.Value = value;
        entry.Written = true;
    }

    /// <summary>family 是該值的 Slot 型別。</summary>
    public void Write<TSlot>(string key, object value) where TSlot : FormulaSlotBase => Write(typeof(TSlot), key, value);

    public bool TryRead<TSlot>(string key, out object value) where TSlot : FormulaSlotBase => TryRead(typeof(TSlot), key, out value);

    /// <summary>讓這一格回到未寫入；之後讀到的是各定義自己的初始內容。</summary>
    public bool Remove(Type family, string key) => Entries.Remove(KeyOf(family, key));

    /// <summary>清空整個值庫。</summary>
    public void Clear() => entries?.Clear();

    /// <summary>寫入過的每一格（檢視與除錯用）。</summary>
    public IEnumerable<(Type Family, string Key, object Value)> WrittenEntries
    {
        get
        {
            foreach (var pair in Entries)
                if (pair.Value.Written) yield return (pair.Key.Item1, pair.Key.Item2, pair.Value.Value);
        }
    }

    /// <summary>記下整個值庫目前的內容，供之後 <see cref="Restore"/>（試算後復原、失敗回復）。值以深層複製保存，Unity 物件引用沿用。</summary>
    public GraphStoreSnapshot Capture()
    {
        var snapshot = new GraphStoreSnapshot(this);
        foreach (var pair in Entries)
            snapshot.Values.Add(pair.Key, (GraphDeepCopy.Copy(pair.Value.Value), pair.Value.Written));
        return snapshot;
    }

    /// <summary>回到 <see cref="Capture"/> 當時的內容；之後才出現的格子移除。只接受本值庫的快照，同一份可重複還原。</summary>
    public void Restore(GraphStoreSnapshot snapshot)
    {
        if (snapshot == null) throw new ArgumentNullException(nameof(snapshot));
        if (!ReferenceEquals(snapshot.Owner, this)) throw new ArgumentException("快照不屬於這個值庫。", nameof(snapshot));
        Entries.Clear();
        // 再複製一次，同一份快照可以重複還原。
        foreach (var pair in snapshot.Values)
            Entries.Add(pair.Key, new Entry { Value = GraphDeepCopy.Copy(pair.Value.value), Written = pair.Value.written });
    }

#if UNITY_EDITOR
    // 關掉 Domain Reload 時 static／非序列化狀態會跨 Play 存活；進 Play 一律從未寫入開始，和有 Reload 時一致。
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ClearLoadedStoresOnPlay()
    {
        foreach (GraphStore store in Resources.FindObjectsOfTypeAll<GraphStore>()) store.Clear();
    }
#endif
}

/// <summary>值庫裡預先放好的一格：Key＋型別化的值（借用該族的 Slot 存預設值，族身分也由它決定）。</summary>
[Serializable]
public sealed class GraphStorePreset
{
    [SerializeField] private string _key;

    [SerializeReference] private FormulaSlotBase _slot;

    public GraphStorePreset() { }

    public GraphStorePreset(string key, FormulaSlotBase slot)
    {
        _key = key;
        _slot = slot;
    }

    public string Key => _key;

    /// <summary>存放值的 Slot；型別遺失時為 null。</summary>
    public FormulaSlotBase Slot => _slot;

    public Type FamilyType => _slot?.FamilyType;

    /// <summary>預放的值（資產上的那一份，不要原地修改）。</summary>
    public object Value => _slot?.DefaultObject;
}

/// <summary><see cref="GraphStore.Capture"/> 的不透明結果；只能交回同一個值庫還原。</summary>
public sealed class GraphStoreSnapshot
{
    internal readonly GraphStore Owner;
    internal readonly Dictionary<(Type, string), (object value, bool written)> Values = new Dictionary<(Type, string), (object value, bool written)>();

    internal GraphStoreSnapshot(GraphStore owner) => Owner = owner;
}
}
