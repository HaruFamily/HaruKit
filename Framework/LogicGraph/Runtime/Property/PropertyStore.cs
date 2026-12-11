namespace HaruFamily.Framework.LogicGraph
{
using System;
using System.Collections.Generic;
using UnityEngine;
using HaruFamily.DependencyCore.GraphKit;

/// <summary>一個 LogicGraph runtime instance 的 Property 儲存；不寫回圖或共用 Asset 定義。</summary>
internal sealed class PropertyStore
{
    private PropertyScope root;

    internal PropertyScope Root(IEnumerable<GraphProperty> properties)
    {
        root ??= new PropertyScope(properties, null);
        root.RegisterDefinitions(properties);
        return root;
    }

    /// <summary>把所有 scope 的目前值退回未寫入狀態。</summary>
    // 不丟掉 scope 物件：已經拿到 scope 的 TokenTable 會繼續用手上那一份，換新的只會讓明確初始化對它們無效。
    internal void Initialize() => root?.Initialize();

    /// <summary>記下所有 scope 的目前值；尚未建立任何 scope 時回 null。</summary>
    internal PropertyScope.Snapshot Capture() => root?.Capture();

    /// <summary>回到 Capture 當時的值；之後才出現的 scope 與定義退回未寫入。null 表示當時還沒有任何值。</summary>
    internal void Restore(PropertyScope.Snapshot snapshot)
    {
        if (snapshot == null) root?.Initialize();
        else root?.Restore(snapshot);
    }
}

internal sealed class PropertyScope
{
    private sealed class Value
    {
        public object Current;
        public bool Written;
        public object Initial;
        public bool HasInitial;
    }

    private sealed class PropertyReferenceComparer : IEqualityComparer<GraphProperty>
    {
        internal static readonly PropertyReferenceComparer Instance = new();
        public bool Equals(GraphProperty x, GraphProperty y) => ReferenceEquals(x, y);
        public int GetHashCode(GraphProperty value) => System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(value);
    }

    private readonly Dictionary<GraphProperty, Value> values = new(PropertyReferenceComparer.Instance);
    private readonly Dictionary<(ScriptableObject asset, GraphNode caller), PropertyScope> assets = new();
    private readonly PropertyScope parent;
    private readonly PropertyScope persistent;
    private bool ended;
    private int generation;

    internal object Identity => persistent ?? this;

    private PropertyScope(PropertyScope persistent, PropertyScope parent)
    {
        this.persistent = persistent;
        this.parent = parent;
        generation = persistent.generation;
    }

    // 圖外寫入的暫存值交給下一次執行；獨立求值只看快照，不消耗待執行的輸入。
    internal PropertyScope BeginExecution(bool consumeExternalWrites = false)
    {
        var scope = new PropertyScope(this, null);
        foreach (var pair in values)
        {
            if (pair.Key.RetainValue || !pair.Value.Written) continue;
            scope.values.Add(pair.Key, new Value { Current = pair.Value.Current, Written = true });
            if (!consumeExternalWrites) continue;
            pair.Value.Current = null;
            pair.Value.Written = false;
            pair.Value.Initial = null;
            pair.Value.HasInitial = false;
        }
        return scope;
    }

    internal void EndExecution()
    {
        ended = true;
        values.Clear();
        foreach (PropertyScope scope in assets.Values) scope.EndExecution();
    }

    internal PropertyScope(IEnumerable<GraphProperty> properties, PropertyScope parent)
    {
        this.parent = parent;
        RegisterDefinitions(properties);
    }

    internal void RegisterDefinitions(IEnumerable<GraphProperty> properties)
    {
        foreach (GraphProperty property in properties ?? Array.Empty<GraphProperty>())
            if (property != null && !values.ContainsKey(property)) Register(property);
    }

    internal PropertyScope Asset(ScriptableObject asset, GraphNode caller, IEnumerable<GraphProperty> properties)
    {
        var key = (asset, caller);
        if (!assets.TryGetValue(key, out PropertyScope scope))
        {
            scope = persistent == null
                ? new PropertyScope(properties, this)
                : new PropertyScope(persistent.Asset(asset, caller, properties), this);
            assets.Add(key, scope);
        }
        // 共用資產可在 scope 建立後新增定義；必須先在該呼叫位置登記，不能落到父層而合併不同呼叫者。
        (scope.persistent ?? scope).RegisterDefinitions(properties);
        return scope;
    }

    internal T Read<T>(GraphProperty property)
    {
        if (!TryFind(property, out Value value)) return default;
        if (!property.RetainValue && !value.Written && !value.HasInitial)
        {
            value.Initial = GraphDeepCopy.Copy(property.InitialValue);
            value.HasInitial = true;
        }
        object current = value.Written ? value.Current : property.RetainValue ? property.InitialValue : value.Initial;
        return current is T typed ? typed : default;
    }

    internal bool Write<T>(GraphProperty property, T value)
    {
        if (property != null && !property.RetainValue && IsEnded) return false;
        if (!TryFind(property, out Value entry)) return false;
        entry.Current = value;
        entry.Written = true;
        return true;
    }

    internal bool IsWritten(GraphProperty property)
        => TryFind(property, out Value value) && value.Written;

    internal void Initialize()
    {
        generation++;
        foreach (Value value in values.Values)
        {
            value.Current = null;
            value.Written = false;
            value.Initial = null;
            value.HasInitial = false;
        }
        foreach (PropertyScope scope in assets.Values) scope.Initialize();
    }

    /// <summary>一個保存用 scope 與其資產呼叫 scope 的值快照。</summary>
    internal sealed class Snapshot
    {
        internal readonly Dictionary<GraphProperty, (object current, bool written)> Values = new(PropertyReferenceComparer.Instance);
        internal readonly Dictionary<(ScriptableObject asset, GraphNode caller), Snapshot> Assets = new();
    }

    // 只對保存用 scope（圖實例 root 與其資產呼叫位置）有意義；單次執行的暫存 scope 隨執行結束，不在快照內。
    // 值用深層複製隔開：清單這類參考型別在快照之後被原地修改，還原時仍回到當時的內容。
    internal Snapshot Capture()
    {
        var snapshot = new Snapshot();
        foreach (var pair in values)
            if (pair.Value.Written) snapshot.Values.Add(pair.Key, (GraphDeepCopy.Copy(pair.Value.Current), true));
        foreach (var pair in assets) snapshot.Assets.Add(pair.Key, pair.Value.Capture());
        return snapshot;
    }

    internal void Restore(Snapshot snapshot)
    {
        // 與 Initialize 相同：換代讓還握著舊暫存值的執行表丟掉它們。
        generation++;
        foreach (var pair in values)
        {
            Value value = pair.Value;
            value.Initial = null;
            value.HasInitial = false;
            if (snapshot.Values.TryGetValue(pair.Key, out var saved))
            {
                // 再複製一次，同一份快照可以重複還原。
                value.Current = GraphDeepCopy.Copy(saved.current);
                value.Written = true;
            }
            else
            {
                value.Current = null;
                value.Written = false;
            }
        }
        foreach (var pair in assets)
        {
            if (snapshot.Assets.TryGetValue(pair.Key, out Snapshot child)) pair.Value.Restore(child);
            else pair.Value.Initialize();
        }
    }

    private bool TryFind(GraphProperty property, out Value value)
    {
        value = null;
        if (property == null) return false;
        if (persistent != null)
        {
            if (property.RetainValue) return persistent.TryFind(property, out value);
            // 已結束的執行表可能仍被延後求值持有；不讓暫存值延長生命週期。
            if (IsEnded)
            {
                if (!persistent.TryFind(property, out _)) return false;
                value = new Value();
                return true;
            }
            if (generation != persistent.generation)
            {
                values.Clear();
                generation = persistent.generation;
            }
            if (!persistent.values.ContainsKey(property))
                return parent != null && parent.TryFind(property, out value);
            if (!values.TryGetValue(property, out value)) value = Register(property);
            return true;
        }
        if (values.TryGetValue(property, out value)) return true;
        return parent != null && parent.TryFind(property, out value);
    }

    private Value Register(GraphProperty property)
    {
        var value = new Value();
        values.Add(property, value);
        return value;
    }

    private bool IsEnded => ended || (parent?.IsEnded ?? false);
}
}
