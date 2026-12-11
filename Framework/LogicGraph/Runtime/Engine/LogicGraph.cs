namespace HaruFamily.Framework.LogicGraph
{
using Cysharp.Threading.Tasks;
using System;
using System.Collections;
using System.Collections.Generic;
using System.Threading;
using UnityEngine;
using HaruFamily.DependencyCore.GraphKit;

#if UNITY_EDITOR
using UnityEditor;
#endif


[Serializable]
public partial class LogicGraph<TTiming, TPack> : IGraphDocument, ITokenOwner, IPropertyOwner, IGraphExecutionDocument, IGraphDocumentValidation,
    IGraphViewStateOwner, IGraphRootKeyDisplay
where TTiming : Enum
{
    [SerializeReference]
    public List<ActionTimingGroup<TTiming, TPack>> ActionGroups = new();

    /// <summary>畫布上的 HEAD 們＝全部時機群組。編輯器透過 IGraphDocument 讀它，不認識 TTiming。</summary>
    IList IGraphDocument.Roots => ActionGroups;

    void IGraphDocument.Verify() => Verify();

    object IGraphDocument.DeepCopy() => DeepCopy();

    Type IGraphDocument.PackType => typeof(TPack);

    Type IGraphDocument.ItemSlotType => typeof(ActionSlot<TPack>);

    // 時機限制與驗證使用同一份 Usage，GraphKit 不需認識 Timing 或 Owner 的專案介面。
    IReadOnlyList<object> IGraphDocument.RootKeys(UnityEngine.Object owner)
    {
        var values = Enum.GetValues(typeof(TTiming));
        var all = new List<object>(values.Length);
#if UNITY_EDITOR
        var usage = ReadUsage(owner);
#endif
        foreach (TTiming v in values)
        {
#if UNITY_EDITOR
            if (!usage.Allows(v)) continue;
#endif
            all.Add(v);
        }
        return all;
    }

    object IGraphDocument.KeyOf(object root)
        => root is ActionTimingGroup<TTiming, TPack> g ? g.Timing : null;

    string IGraphDocument.TitleOf(object root)
        => root is ActionTimingGroup<TTiming, TPack> g ? HGEnumLabels.GetName(g.Timing) : "（未指定時機）";

    string IGraphRootKeyDisplay.TitleOfKey(object rootKey)
        => rootKey is TTiming timing ? HGEnumLabels.GetName(timing) : rootKey?.ToString() ?? "";

    string IGraphDocument.RootChip => "時機";

    string IGraphDocument.RootNoun => "時機";

    string IGraphDocument.WindowTitle => "LogicGraph";

    HGCapabilities IGraphDocument.Capabilities => HGCapabilities.SharedAssets | HGCapabilities.Tokens | HGCapabilities.Properties;

    IList IGraphDocument.ItemsOf(object root)
        => root is ActionTimingGroup<TTiming, TPack> g ? g.Actions : null;

    object IGraphDocument.AddRoot(object key)
    {
        if (key is not TTiming timing) return null;

        foreach (var existing in ActionGroups)
            if (existing != null && EqualityComparer<TTiming>.Default.Equals(existing.Timing, timing)) return existing;

        var group = new ActionTimingGroup<TTiming, TPack> { Timing = timing };
        ActionGroups.Add(group);
        return group;
    }

    [SerializeField, HideInInspector]
    private bool _validated;

    // 座標住在各自的頭端（ActionTimingGroup / ActionSlot）與 GraphNode 上，這裡不再有旁路版面表。
    // 候選節點則掛在這裡：所有時機畫在同一張畫布，那張畫布的頭端就是整套 LogicGraph。
    [SerializeReference, HideInInspector]
    private List<GraphNode> _orphans = new();

    /// <summary>時機畫布的候選節點清單。只供編輯，不執行、不驗證。</summary>
    public List<GraphNode> Orphans
    {
        get { _orphans ??= new List<GraphNode>(); return _orphans; }
    }

    // 具名Token的頭端清單：每一筆有自己的畫布與候選池，是這張圖的對外端點。
    [SerializeReference, HideInInspector]
    private List<GraphToken> _endpoints = new();

    /// <summary>本圖的具名Token。從端點開始的整棵子樹都是正式資料。</summary>
    public List<GraphToken> Tokens
    {
        get { _endpoints ??= new List<GraphToken>(); return _endpoints; }
    }

    [SerializeReference, HideInInspector]
    private List<GraphProperty> _properties = new();

    public List<GraphProperty> Properties
    {
        get { _properties ??= new List<GraphProperty>(); return _properties; }
    }

    // 節點圖的收合版面。只給編輯器用，不影響執行與驗證。
    [SerializeField, HideInInspector]
    private GraphViewState _viewState = new();

    GraphViewState IGraphViewStateOwner.ViewState => _viewState ??= new GraphViewState();

    [NonSerialized] private bool _hasLoggedValidationFailure;
    [NonSerialized] private bool runtimeValidationChecked;
    [NonSerialized] private string runtimeValidationError;
    [NonSerialized] private GraphExecutionSource executionSource;
    [NonSerialized] private string executionRevision;
    [NonSerialized] private List<GraphExecutionSession> activeExecutions;
    [NonSerialized] private int executionInstance;
    [NonSerialized] private ScopeNode scopeRoot;
    private static int nextExecutionInstance;

    public GraphExecutionSource ExecutionSource => executionSource ??= new GraphExecutionSource();
    public string ExecutionRevision => executionRevision ??= Guid.NewGuid().ToString("N");

    public bool IsValidated => _validated;

    /// <summary>程式修改圖後呼叫，使驗證失效。編輯器中再由 Inspector 或 LogicGraphEditor.Verify(owner) 驗證含 Usage 的規則。</summary>
    public void InvalidateValidation()
    {
        _validated = false;
        runtimeValidationChecked = false;
        runtimeValidationError = null;
        _hasLoggedValidationFailure = false;
        executionRevision = Guid.NewGuid().ToString("N");
    }

    /// <summary>標記已自行確認的圖；只設定驗證旗標，不略過 runtime 首次結構檢查。</summary>
    public void MarkValidated() => _validated = true;

    /// <summary>深層複製整套動作集（含 ActionGroups / Orphans / _validated 的 SerializeReference 多型樹）。Owner 建構期抄給實體用，免共用 SO 被 runtime 改動污染。</summary>
    /// <remarks>沿用來源的驗證狀態與已完成的 runtime 結構檢查結果，不會替未驗證的圖補驗證。Unity Object 引用仍共用（含 Property 指定的值庫，所以複本與來源讀寫同一格）。</remarks>
    public LogicGraph<TTiming, TPack> DeepCopy()
    {
        var copy = GraphDeepCopy.Copy(this);
        if (copy == null)
        {
            Debug.LogError("[LogicGraph] DeepCopy 失敗，回傳空動作集。");
            return new LogicGraph<TTiming, TPack>();
        }
        copy.executionSource = ExecutionSource;
        copy.executionRevision = ExecutionRevision;
        // 複本此刻與來源結構相同：來源已做過的 runtime 結構檢查（含結果）直接沿用，不必每份複本重驗一次。
        // 來源還沒檢查過時複本照常在首次使用時檢查；之後用程式改圖仍要呼叫 InvalidateValidation()。
        copy.runtimeValidationChecked = runtimeValidationChecked;
        copy.runtimeValidationError = runtimeValidationError;
        return copy;
    }

    public bool HasContent()
    {
        return (ActionGroups?.Count ?? 0) > 0
            || (_orphans?.Count ?? 0) > 0
            || (_endpoints?.Count ?? 0) > 0
            || (_properties?.Count ?? 0) > 0;
    }

    private bool EnsureRuntimeValidation()
    {
        if (!runtimeValidationChecked)
        {
            TryValidate(out runtimeValidationError);
            runtimeValidationChecked = true;
        }
        return runtimeValidationError == null;
    }

    /// <summary>建立本圖的具名求值表。首次使用檢查實際圖內容，失敗回空表；獨立查詢不建立時機執行觀察 session。</summary>
    public TokenTable<TPack> CreateTokenTable()
    {
        if (!EnsureRuntimeValidation())
        {
            if (!_hasLoggedValidationFailure)
            {
                Debug.LogError($"[LogicGraph] 圖內容不合法，停止求值：{runtimeValidationError}");
                _hasLoggedValidationFailure = true;
            }
            return new TokenTable<TPack>();
        }

        var table = new TokenTable<TPack> { Scope = scopeRoot ??= new ScopeNode() };
        foreach (var endpoint in Tokens) table.Register(endpoint);
        return table;
    }

    // 衍生型別 GetFields 不會回 base class 的 private 欄位 — 手動沿繼承鏈往上抓 DeclaredOnly。
    private static IEnumerable<System.Reflection.FieldInfo> InstanceFields(Type type)
    {
        const System.Reflection.BindingFlags flags = System.Reflection.BindingFlags.Instance
                                                   | System.Reflection.BindingFlags.Public
                                                   | System.Reflection.BindingFlags.NonPublic
                                                   | System.Reflection.BindingFlags.DeclaredOnly;
        while (type != null && type != typeof(object))
        {
            foreach (var f in type.GetFields(flags)) yield return f;
            type = type.BaseType;
        }
    }

    /// <summary>這個時機有沒有任何動作欄位；逐時機觸發大量圖時用來略過空時機，不配置清單。</summary>
    public bool HasActions(TTiming timing)
    {
        if (ActionGroups == null) return false;
        foreach (var g in ActionGroups)
            if (g != null && EqualityComparer<TTiming>.Default.Equals(g.Timing, timing))
                return g.Actions != null && g.Actions.Count > 0;
        return false;
    }

    public List<ActionSlot<TPack>> GetActions(TTiming timing)
    {
        if (ActionGroups == null) return new List<ActionSlot<TPack>>();
        foreach (var g in ActionGroups)
        {
            if (g == null) continue;
            if (EqualityComparer<TTiming>.Default.Equals(g.Timing, timing))
                return g.Actions ?? new List<ActionSlot<TPack>>();
        }
        return new List<ActionSlot<TPack>>();
    }

    /// <summary>依清單順序執行指定時機的動作；此多載不帶呼叫端生命週期取消。</summary>
    public UniTask TriggerAction(TTiming timing, TPack pack)
        => TriggerAction(timing, pack, CancellationToken.None);

    /// <summary>依清單順序執行指定時機的動作，並將呼叫端的生命週期取消傳入 TokenTable；每次呼叫建立新的表。</summary>
    /// <remarks>首次使用檢查實際圖內容；不合法時以 InvalidOperationException 傳回失敗，不執行動作。節點沿用 tokens.CancellationToken，取消與例外向 await 呼叫端傳遞。</remarks>
    public UniTask TriggerAction(TTiming timing, TPack pack, CancellationToken cancellationToken, string executionName = null)
        => TriggerAction(timing, pack, cancellationToken, executionName, true);

    /// <summary>
    /// 當場跑完指定時機的動作：不建立觀察 session（編輯器的 Hold 不會讓它停下來），回傳前必須已經完成。
    /// 給「結果要立刻確定」的呼叫端用，例如規則結算、試算、自動化模擬。
    /// </summary>
    /// <remarks>動作的例外原樣丟出。有節點真的等待（時間、外部工作）時取消這次執行並丟 InvalidOperationException；已發生的副作用不回滾。</remarks>
    public void TriggerActionImmediate(TTiming timing, TPack pack, string executionName = null)
    {
        using var cancellation = new CancellationTokenSource();
        UniTask task = TriggerAction(timing, pack, cancellation.Token, executionName, false);
        UniTask.Awaiter awaiter = task.GetAwaiter();
        if (awaiter.IsCompleted)
        {
            awaiter.GetResult();
            return;
        }
        // 還在等的那一段不能留著在背景繼續改狀態：取消它，並讓它的結束（取消例外）有人接。
        cancellation.Cancel();
        task.Forget();
        throw new InvalidOperationException($"[LogicGraph] {executionName ?? timing.ToString()} 沒有當場完成：有節點在等待。立即執行的圖不能使用會等待的節點。");
    }

    private async UniTask TriggerAction(TTiming timing, TPack pack, CancellationToken cancellationToken, string executionName, bool observe)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!EnsureRuntimeValidation())
            throw new InvalidOperationException($"[LogicGraph] {executionName ?? timing.ToString()} 圖內容不合法，拒絕執行：{runtimeValidationError}");
        var tokens = CreateTokenTable();
        var actions = GetActions(timing);
        tokens.ExecutionCancellation = cancellationToken;
        GraphExecutionSession execution = null;
        if (observe && ExecutionSource.IsObserved)
        {
            if (executionInstance == 0) executionInstance = Interlocked.Increment(ref nextExecutionInstance);
            execution = ExecutionSource.Begin(executionName ?? $"實例 {executionInstance} · {timing}", ExecutionRevision, cancellationToken);
            tokens.Execution = execution;
            tokens.ExecutionCancellation = execution.CancellationToken;
            (activeExecutions ??= new List<GraphExecutionSession>()).Add(execution);
        }
        try
        {
            foreach (var a in actions)
            {
                tokens.ExecutionCancellation.ThrowIfCancellationRequested();
                if (a != null) await a.Execute(pack, tokens);
            }
            tokens.ExecutionCancellation.ThrowIfCancellationRequested();
            execution?.Complete();
        }
        catch (OperationCanceledException) { execution?.Dispose(); throw; }
        catch (Exception) { execution?.Fail(); throw; }
        finally
        {
            if (execution != null)
            {
                execution.Dispose();
                activeExecutions.Remove(execution);
            }
        }
    }

    /// <summary>Releases observed waits when this runtime graph instance is retired. Other copies remain independent.</summary>
    public void CancelObservedExecutions()
    {
        if (activeExecutions == null) return;
        foreach (var execution in activeExecutions.ToArray()) execution.Cancel();
    }
}

[Serializable]
public class ActionTimingGroup<TTiming, TPack> : IGraphHead, ISequentialActionContainer where TTiming : Enum
{
    IReadOnlyList<ActionSlotBase> ISequentialActionContainer.SequentialActions => Actions;
    // 節點圖上不顯示：改下去會跟別的群組撞同一個時機。要換時機就刪掉這顆、重新建一顆。
    [HGHide]
    public TTiming Timing;

    [SerializeReference]
    public List<ActionSlot<TPack>> Actions = new();

    // 群組在節點圖上畫成一顆節點（Header＝時機名、本體＝動作清單），所以它自己要記得座標。
    // 和 ActionSlot 同一套形狀：_hasPos 為 false 代表沒手動擺過，交給自動排版。
    [SerializeField, HideInInspector]
    private Vector2 _pos;

    [SerializeField, HideInInspector]
    private bool _hasPos;

    public Vector2 Pos
    {
        get => _pos;
        set { _pos = value; _hasPos = true; }
    }

    public bool HasPos => _hasPos;

    public void ClearPos() { _hasPos = false; _pos = Vector2.zero; }
}

}
