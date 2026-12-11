namespace HaruFamily.Framework.LogicGraph
{
using Cysharp.Threading.Tasks;
using System;
using UnityEngine;
using HaruFamily.DependencyCore.GraphKit;

/// <summary>可接常數、公式、資產或 Token 的求值欄位。具體 Slot 型別是公式族的身分，同結果型別仍可分成不同族。</summary>
/// <remarks>固定設定用一般序列化欄位；需要由圖提供數值時使用 Slot。新增族需搭配 Formula 與 FormulaAsset 型別。</remarks>
[Serializable]
public abstract class FormulaSlot<TResult, TFormula, TToken, TAsset, TPack> : FormulaSlotBase, IFormulaSlot<TResult, TPack>, IFormulaFamilyDeclaration
    where TAsset : FormulaAssetBase<TResult, TPack>
    where TFormula : FormulaBase<TResult, TPack>
    where TToken : FormulaTokenBase<TResult, TPack>
{
    [SerializeField]
    protected TResult _default = default;

    // 唯一來源：節點決定這個欄位取值方式，不再有 UseType 與三個來源欄位互相打架的可能。
    [SerializeReference]
    private GraphNode _node;

    // 型別不符每個 Slot 只吼一次，避免逐次求值洗版。
    [NonSerialized] private bool _loggedMismatch;

    protected FormulaSlot() => FormulaFamily.Register(this);

    /// <summary>帶初始常數值；僅未接來源時使用。</summary>
    protected FormulaSlot(TResult defaultValue)
    {
        _default = defaultValue;
        FormulaFamily.Register(this);
    }

    public override GraphNode Node => _node;

    public override void SetNode(GraphNode node) => _node = node;

    public override Type ResultType => typeof(TResult);
    public override Type PackType => typeof(TPack);
    public override Type BodyBaseType => typeof(TFormula);
    public override Type CandidateBodyBaseType => AllowCompatibleResult ? typeof(IFormula<TPack>) : BodyBaseType;
    public override Type AssetBaseType => typeof(TAsset);
    public override Type TokenType => typeof(TToken);

    public override object DefaultObject
    {
        get => _default;
        set
        {
            if (value is TResult typed) { _default = typed; return; }
            if (value == null && !typeof(TResult).IsValueType) { _default = default; return; }
            Debug.LogWarning($"[LogicGraph] 預設值型別不符（欄位 {typeof(TResult).Name}，傳入 {value?.GetType().Name ?? "null"}），忽略。");
        }
    }

    public override bool AcceptsBody(GraphNodeContent body)
        => body is TFormula || (body is IFormula<TPack> && AcceptsCompatibleBody(body));

    public override bool AcceptsAsset(ScriptableObject asset) => asset is TAsset;

    // 只認同族，不認同結果型別：string 同時有 String 與 Key 兩族，收下別族的Token等於從側門繞過那一族的規則。
    public override bool AcceptsToken(GraphToken endpoint)
        => endpoint is TToken && !endpoint.IsObsolete && endpoint.PackType == PackType;

    public override bool AcceptsProperty(GraphProperty property) => property?.FamilyType == FamilyType;

    /// <summary>未接來源時的常數值；已接來源失敗時使用 default(TResult)。</summary>
    public TResult Default { get => _default; set => _default = value; }

    /// <summary>未接來源時解析欄位設定；可依本次上下文取值，不改變停用或來源失敗時的保底值。</summary>
    protected virtual TResult EvaluateUnlinked(TPack pack) => _default;

    /// <summary>透過此入口求子公式值，沿用收到的 pack 與 tokens，以保留停用、保底值、Token／資產作用域與執行觀察處理。</summary>
    /// <remarks>每次呼叫重新求值；節點本體的例外與取消都向呼叫端傳遞，不改用 default。</remarks>
    public async UniTask<TResult> Evaluate(TPack pack, TokenTable<TPack> tokens)
    {
        if (_node == null) return EvaluateUnlinked(pack);

        // 停用不解析未接線設定，避免停用的來源改為操作另一個對象。
        if (_node.Disabled) return default;

        using var visit = tokens?.EnterNode(_node);
        try
        {
            if (visit != null) await visit.WaitAsync();
            var result = await EvaluateCore(pack, tokens);
            visit?.Complete();
            return result;
        }
        catch (OperationCanceledException) { visit?.Cancel(); throw; }
        // 求值例外不吞掉：靜默換成 default 會讓錯誤的數值繼續往下算，和動作例外一樣中止流程。
        catch (Exception exception) { visit?.Fail(exception); throw; }
    }

    private async UniTask<TResult> EvaluateCore(TPack pack, TokenTable<TPack> tokens)
    {
        switch (_node.Kind)
        {
            case NodeKind.Inline:
            {
                var body = _node.BodyObject;
                if (!AcceptsBody(body) || body is not IFormula<TPack> formula) return Mismatch("公式");
                if (body is TFormula native) return await native.Evaluate(pack, tokens);
                object value = await formula.EvaluateObject(pack, tokens);
                if (value == null && default(TResult) is null) return default;
                return value is TResult typed ? typed : Mismatch("公式");
            }
            case NodeKind.Asset:
            {
                var asset = _node.GetAsset<TAsset>();
                if (asset == null) return Mismatch("資產");
                // 資產根停用與 inline 停用相同：採用型別 default，不求值參數。
                if (asset.Root?.Disabled == true) return default;
                return await asset.Evaluate(pack, tokens, _node, _node.Bindings);
            }
            case NodeKind.Token:
            {
                // 求值一律經過 TokenTable：呼叫端的參數覆蓋與循環偵測都在那裡，
                // 直接呼叫端點的 Slot 會繞過兩者。
                var endpoint = _node.Token;
                if (!AcceptsToken(endpoint) || string.IsNullOrEmpty(endpoint.Name)) return Mismatch("Token");
                if (tokens == null || !tokens.Has(FamilyType, endpoint.Name)) return Mismatch("Token");
                return await tokens.Resolve<TResult>(FamilyType, endpoint.Name, pack);
            }
            case NodeKind.Property:
            {
                GraphProperty property = _node.Property;
                // 值住在 Property 指定的值庫；沒有儲存位置（未指定值庫）由驗證報錯，求值走保底。
                if (property?.FamilyType != FamilyType || !property.IsBound) return Mismatch("Property");
                object value = property.CurrentValue;
                if (value == null && default(TResult) is null) return default;
                return value is TResult typed ? typed : Mismatch("Property");
            }
            default:
                return default;   // Empty：存檔驗證會擋，求值使用型別預設值。
        }
    }

    private TResult Mismatch(string what)
    {
        if (!_loggedMismatch)
        {
            _loggedMismatch = true;
            Debug.LogWarning($"[LogicGraph] {typeof(TResult).Name} 欄位接的{what}為空或型別不符，改用 default({typeof(TResult).Name})。");
        }
        return default;
    }
}

}
