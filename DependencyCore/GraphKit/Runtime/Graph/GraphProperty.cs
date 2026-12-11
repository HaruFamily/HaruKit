namespace HaruFamily.DependencyCore.GraphKit
{
using System;
using UnityEngine;

/// <summary>圖層的具名型別化儲存定義；節點只引用。值存在它指定的 <see cref="GraphStore"/> 值庫裡，以（族, Key）為鍵。</summary>
[Serializable]
public class GraphProperty
{
    [SerializeField]
    private string _name;

    [SerializeField, HideInInspector]
    private string _id;

    [SerializeReference]
    private FormulaSlotBase _slot;

    // null 是參考型別合法的初始值，與庫歸屬或保留時間無關。
    [SerializeField]
    private bool _nullInitialValue;

    public bool InitialValueIsNull
    {
        get => _nullInitialValue;
        set => _nullInitialValue = value && ResultType != null && !ResultType.IsValueType;
    }

    public void SetInitialValue(object value)
    {
        if (_slot == null) return;
        InitialValueIsNull = value == null;
        _slot.DefaultObject = value;
    }

    // 值存在哪：值庫資產＋Key。值庫決定和誰共用，Key 決定是值庫裡的哪一格。
    [SerializeField]
    private GraphStore _store;

    // 空字串＝沿用名稱當 Key；只有同一個值庫裡要和名稱不同時才另外指定。
    [SerializeField]
    private string _key;

    /// <summary>目前值存放的值庫。未指定時這顆 Property 沒有儲存位置：讀到初始內容、寫入失敗，驗證會報錯。</summary>
    public GraphStore Store { get => _store; set => _store = value; }

    /// <summary>值庫裡的 Key；沒有另外指定時就是名稱。</summary>
    public string Key
    {
        get => string.IsNullOrEmpty(_key) ? Name : _key;
        set => _key = string.IsNullOrWhiteSpace(value) ? null : value.Trim();
    }

    /// <summary>是否另外指定了 Key（false＝沿用名稱）。</summary>
    public bool HasExplicitKey => !string.IsNullOrEmpty(_key);

    /// <summary>值庫、族與 Key 都齊全，才有地方存值。</summary>
    public bool IsBound => _store != null && FamilyType != null && !string.IsNullOrEmpty(Key);

    public GraphProperty() { }

    public GraphProperty(string name, FormulaSlotBase slot)
    {
        _name = name;
        _slot = slot;
    }

    /// <summary>顯示名稱，在同一變數庫內跨族唯一。</summary>
    public string Name
    {
        get => string.IsNullOrEmpty(_name) ? null : _name;
        set => _name = string.IsNullOrWhiteSpace(value) ? null : value.Trim();
    }

    /// <summary>型別宣告用的欄位，同時保存 Property 的初始內容。</summary>
    public FormulaSlotBase Slot => _slot;

    /// <summary>換值型別＝換整個 Slot。Id、名稱與目前值狀態不動。</summary>
    public void SetSlot(FormulaSlotBase slot)
    {
        _slot = slot;
        InitialValueIsNull = _nullInitialValue;
    }

    /// <summary>值型別。Slot 未指定時為 null。</summary>
    public Type ResultType => _slot?.ResultType;

    /// <summary>族身分（＝Slot 型別）。寫入須同族；讀取依接收 Slot 的相容政策。</summary>
    public Type FamilyType => _slot?.FamilyType;

    /// <summary>穩定識別碼，改名不影響。</summary>
    public string Id => _id;

    /// <summary>沒有識別碼時補一個，已存在則沿用；回傳最終識別碼。</summary>
    public string EnsureId()
    {
        if (string.IsNullOrEmpty(_id)) _id = Guid.NewGuid().ToString("N");
        return _id;
    }

    /// <summary>複製定義後必須換新識別碼，否則兩份定義共用同一筆焦點與引用。</summary>
    public void ResetId() => _id = null;

    /// <summary>初始內容，可明確指定 null；定義的型別 Slot 不參與求值。</summary>
    public object InitialValue => _nullInitialValue ? null : _slot?.DefaultObject;

    /// <summary>目前值。尚未寫入時回初始內容的執行期副本（落地在值庫裡，之後讀到同一份）；沒有儲存位置時回定義上的初始內容。</summary>
    public object CurrentValue => IsBound ? _store.Read(FamilyType, Key, InitialValue) : InitialValue;

    /// <summary>是否已被寫入過。未寫入不是錯誤，讀取一律回初始內容。</summary>
    public bool HasValue => IsBound && _store.IsWritten(FamilyType, Key);

    /// <summary>替換目前值。只替換，不追加、不合併、不去重、不複製。沒有儲存位置時回 false。</summary>
    public bool SetValue(object value)
    {
        if (!IsBound) return false;
        _store.Write(FamilyType, Key, value);
        return true;
    }

    /// <summary>明確初始化：值庫裡這一格回到未寫入，之後讀到初始內容。</summary>
    public void Initialize()
    {
        if (IsBound) _store.Remove(FamilyType, Key);
    }
}

}
