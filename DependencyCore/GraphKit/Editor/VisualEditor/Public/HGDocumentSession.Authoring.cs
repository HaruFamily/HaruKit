namespace HaruFamily.DependencyCore.GraphKit.Editor
{
using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;

/// <summary>Authoring commands share the session rollback and history, and the editor's library rules.</summary>
public sealed partial class HGDocumentSession<TDocument> where TDocument : class, IGraphDocument
{
    private HGModel AuthoringModel() => HGModel.CreateDetachedView(Owner, Document, context.Profile?.RootAdapter);

    /// <summary>Selects a writer's library target without creating a canvas port or changing reader carriers.</summary>
    public HGSessionCommandResult SetPropertyTarget(PropertySlotBase writer, GraphProperty property) => Guard(() =>
    {
        if (writer == null || !Owns(writer) || Document is not IPropertyOwner owner
            || property != null && (!owner.Properties.Contains(property) || !writer.AcceptsProperty(property)))
            return HGSessionCommandResult.Rejected;
        if (property == null ? writer.Node == null : ReferenceEquals(writer.Node?.Property, property))
            return HGSessionCommandResult.NoChange;
        return Apply(() =>
        {
            GraphNode reference = null;
            if (property != null)
            {
                reference = new GraphNode();
                reference.SetProperty(property);
                reference.EnsureId();
            }
            writer.SetNode(reference);
        });
    });

    /// <summary>Creates or configures one caller-owned binding, matching the current asset's family and name.</summary>
    public HGSessionCommandResult ConfigureAssetParameter(GraphNode carrier, Type family, string name,
        bool enabled, bool setDefault, object value) => Guard(() =>
    {
        if (!IsDocumentOwned(carrier) || carrier.Kind != NodeKind.Asset || carrier.AssetObject == null)
            return HGSessionCommandResult.Rejected;
        var parameters = AssetGraphSchema.Read(carrier.AssetObject, out var duplicates);
        if (duplicates.Count != 0) return HGSessionCommandResult.Rejected;
        var parameter = parameters.SingleOrDefault(item => item.Name == name && item.Slot?.FamilyType == family);
        if (parameter?.Slot == null || parameter.PackType != Document.PackType) return HGSessionCommandResult.Rejected;
        var matches = carrier.Bindings.Where(item => item?.Name == name && item.Slot?.FamilyType == family).ToArray();
        if (matches.Length > 1) return HGSessionCommandResult.Rejected;
        var binding = matches.SingleOrDefault();
        if (binding != null && binding.Slot.GetType() != parameter.Slot.GetType()) return HGSessionCommandResult.Rejected;
        if (setDefault && !enabled) return HGSessionCommandResult.Rejected;
        if (setDefault && (value == null ? parameter.Slot.DefaultEditType.IsValueType : !parameter.Slot.DefaultEditType.IsInstanceOfType(value)))
            return HGSessionCommandResult.Rejected;
        if (binding == null && !enabled && !setDefault) return HGSessionCommandResult.NoChange;
        if (binding != null && binding.OverrideEnabled == enabled && (!setDefault || Equals(binding.Slot.DefaultObject, value)))
            return HGSessionCommandResult.NoChange;
        return Apply(() =>
        {
            if (binding == null)
            {
                // Match the canvas: a fresh declared slot, never a clone of the asset's internal expression.
                if (HGReflect.CreateInstance(parameter.Slot.GetType()) is not FormulaSlotBase slot || slot.FamilyType != family)
                    throw new InvalidOperationException("Could not create the asset parameter's declared slot.");
                binding = new NamedFormulaSlot(name, slot);
                carrier.Bindings.Add(binding);
            }
            binding.OverrideEnabled = enabled;
            if (setDefault) binding.Slot.DefaultObject = value;
        });
    });
    /// <summary>Edits carrier state and layout without replacing its identity or connections.</summary>
    public HGSessionCommandResult ConfigureNode(GraphNode node, bool? disabled, bool setNote, string note,
        UnityEngine.Vector2? position, bool clearPosition, GraphNodeMode? mode = null) => Guard(() =>
    {
        if (!IsDocumentOwned(node) || position.HasValue && clearPosition || setNote && note?.Length > 16384)
            return HGSessionCommandResult.Rejected;
        if (position.HasValue && (!FiniteCoordinate(position.Value.x) || !FiniteCoordinate(position.Value.y)))
            return HGSessionCommandResult.Rejected;
        if (mode.HasValue && (!Enum.IsDefined(typeof(GraphNodeMode), mode.Value)
            || mode.Value == GraphNodeMode.Composition && ReadNodeUserCount(node) > 1))
            return HGSessionCommandResult.Rejected;
        bool contentChanged = disabled.HasValue && node.Disabled != disabled.Value
            || mode.HasValue && node.Mode != mode.Value;
        bool noteChanged = setNote && node.Note != note;
        bool positionChanged = position.HasValue && (!node.HasPos || !node.Pos.Equals(position.Value))
            || clearPosition && (node.HasPos || !node.Pos.Equals(UnityEngine.Vector2.zero));
        if (!contentChanged && !noteChanged && !positionChanged) return HGSessionCommandResult.NoChange;
        return Apply(() =>
        {
            if (mode.HasValue) node.Mode = mode.Value;
            if (disabled.HasValue) node.Disabled = disabled.Value;
            if (setNote) node.Note = note;
            if (position.HasValue) node.Pos = position.Value;
            else if (clearPosition) node.ClearPos();
        }, content: contentChanged);
    });

    /// <summary>Sets the author-facing Label of one document-owned action item; null or empty clears it.</summary>
    public HGSessionCommandResult SetActionLabel(ActionSlotBase slot, string label) => Guard(() =>
    {
        if (slot == null || !Owns(slot) || label?.Length > 256) return HGSessionCommandResult.Rejected;
        string next = string.IsNullOrEmpty(label) ? null : label;
        if ((slot.Label ?? string.Empty) == (next ?? string.Empty)) return HGSessionCommandResult.NoChange;
        return Apply(() => slot.Label = next);
    });

    /// <summary>Counts distinct read slots, excluding Property write targets and duplicate union branches.</summary>
    public int ReadNodeUserCount(GraphNode node) => HGModel.NodeUsers(node,
        HGModel.WalkSlots(Document, new HashSet<object>(HGRefComparer.Instance))).Count;

    /// <summary>Checks whether a read reference obeys the carrier's composition/connection mode.</summary>
    public bool CanReferenceNode(GraphNode node, GraphSlotBase target) => HGModel.CanReferenceNode(node, target,
        HGModel.WalkSlots(Document, new HashSet<object>(HGRefComparer.Instance)));

    private static bool FiniteCoordinate(float value) => !float.IsNaN(value) && !float.IsInfinity(value);

    /// <summary>Changes only the group's rectangle; members and node positions are unchanged.</summary>
    public HGSessionCommandResult SetGroupRect(GraphNodeGroup group, UnityEngine.Rect rect) => Guard(() =>
    {
        if (Document is not IGraphViewStateOwner owner || group == null || !owner.ViewState.NodeGroups.Contains(group)
            || !FiniteCoordinate(rect.x) || !FiniteCoordinate(rect.y) || !FiniteCoordinate(rect.width) || !FiniteCoordinate(rect.height)
            || !FiniteCoordinate(rect.xMax) || !FiniteCoordinate(rect.yMax) || rect.width < 0 || rect.height < 0)
            return HGSessionCommandResult.Rejected;
        if (group.Rect.Equals(rect)) return HGSessionCommandResult.NoChange;
        return Apply(() => group.SetRect(rect), content: false);
    });

    private string RootGroupScope => Document is HGAssetDocument asset ? asset.Scope : new HGFocus { Kind = HGFocusKind.Root }.Id;
    private string TokenGroupScope(GraphToken token) => (Document is HGAssetDocument ? RootGroupScope + "/" : "") + "var:" + token.Id;

    public IReadOnlyDictionary<string, string> GroupScopes()
    {
        var scopes = new Dictionary<string, string> { [RootGroupScope] = "Root" };
        foreach (var token in DocumentTokens())
            if (token != null && !string.IsNullOrEmpty(token.Id)) scopes.Add(TokenGroupScope(token), token.Name ?? token.Id);
        return scopes;
    }

    public HGSessionCommandResult CreateGroup(string scope, string name, out string groupId)
    {
        string created = null;
        var result = Guard(() =>
        {
            if (Document is not IGraphViewStateOwner owner || !GroupScopes().ContainsKey(scope) || string.IsNullOrWhiteSpace(name))
                return HGSessionCommandResult.Rejected;
            return Apply(() =>
            {
                var group = new GraphNodeGroup(scope, "", new UnityEngine.Rect(0, 0, 320, 220), 0);
                group.AddTab(name.Trim());
                owner.ViewState.AddNodeGroup(group);
                created = group.Id;
            }, content: false);
        });
        groupId = result == HGSessionCommandResult.Changed ? created : null;
        return result;
    }

    public HGSessionCommandResult EditGroup(GraphNodeGroup group, string name, bool? collapsed, bool delete) => Guard(() =>
    {
        if (Document is not IGraphViewStateOwner owner || group == null || !owner.ViewState.NodeGroups.Contains(group))
            return HGSessionCommandResult.Rejected;
        if (name != null && string.IsNullOrWhiteSpace(name)) return HGSessionCommandResult.Rejected;
        return Apply(() =>
        {
            if (delete) { owner.ViewState.RemoveNodeGroup(group); return; }
            if (name != null)
            {
                if (group.Tabs.Count == 0) group.AddTab(name.Trim());
                else group.SetTabName(0, name.Trim());
            }
            if (collapsed.HasValue) group.SetCollapsed(collapsed.Value);
        }, content: false);
    });

    public HGSessionCommandResult SetGroupMember(GraphNodeGroup group, GraphNode node, bool member) => Guard(() =>
    {
        if (Document is not IGraphViewStateOwner owner || group == null || !owner.ViewState.NodeGroups.Contains(group)
            || !IsDocumentOwned(node) || string.IsNullOrEmpty(node.Id)) return HGSessionCommandResult.Rejected;
        var roots = new List<object>();
        if (group.Scope == RootGroupScope)
        {
            foreach (var root in Document.Roots) roots.Add(root);
            roots.AddRange(Document.Orphans);
        }
        else
        {
            var token = DocumentTokens().SingleOrDefault(item => item != null && TokenGroupScope(item) == group.Scope);
            if (token == null) return HGSessionCommandResult.Rejected;
            roots.Add(token.Slot);
            roots.AddRange(token.Orphans);
        }
        bool visible = roots.Any(root => ReferenceEquals(root, node)
            || HGModel.WalkSlots(root, new HashSet<object>(ReferenceComparer.Instance)).Any(slot => ReferenceEquals(slot.Node, node)));
        if (member && !visible) return HGSessionCommandResult.Rejected;
        return Apply(() =>
        {
            if (member)
                foreach (var other in owner.ViewState.NodeGroups)
                    if (other != null && other.Scope == group.Scope && !ReferenceEquals(other, group)) other.SetMember(node.Id, false);
            group.SetMember(node.Id, member);
        }, content: false);
    });

    public HGSessionCommandResult SetSlotDefault(FormulaSlotBase slot, object value) => Guard(() =>
    {
        if (slot == null || !InspectObjects().Any(item => ReferenceEquals(item, slot))
            || Document is IPropertyOwner properties && properties.Properties.Any(item => ReferenceEquals(item?.Slot, slot)))
            return HGSessionCommandResult.Rejected;
        Type type = slot.DefaultEditType;
        if (type == null || (value == null ? type.IsValueType : !type.IsInstanceOfType(value))) return HGSessionCommandResult.Rejected;
        if (Equals(slot.DefaultObject, value)) return HGSessionCommandResult.NoChange;
        return Apply(() => slot.DefaultObject = GraphDeepCopy.Copy(value));
    });

    public HGSessionCommandResult CreateNode(HGCarrierSource source, out string nodeId)
    {
        string created = null;
        var result = Guard(() =>
        {
            if (source == null || !source.IsValid
                || source.Token != null && !DocumentTokens().Contains(source.Token)
                || source.Property != null && (Document is not IPropertyOwner properties || !properties.Properties.Contains(source.Property)))
                return HGSessionCommandResult.Rejected;
            var shared = InspectObjects();
            return Apply(() =>
            {
                var node = new GraphNode();
                source.Apply(node, shared);
                created = node.EnsureId();
                Document.Orphans.Add(node);
            });
        });
        nodeId = result == HGSessionCommandResult.Changed ? created : null;
        return result;
    }

    /// <summary>
    /// Creates a carrier directly inside one read input as a Composition source, in one Undo step.
    /// This is the background equivalent of dropping a new Node into a Slot: no orphan-pool detour and no wire.
    /// <paramref name="portSource"/> wraps the new carrier for the same acceptance and cycle checks as a connection.
    /// List-append ports and Property write targets are rejected; the replaced source returns to the candidate pool.
    /// </summary>
    public HGSessionCommandResult CreateNodeInSlot(HGCarrierSource source, HGPortRegistry registry, HGPortKey inputKey,
        Func<GraphNode, IHGPortSource> portSource, out string nodeId)
    {
        string created = null;
        var result = Guard(() =>
        {
            if (source == null || !source.IsValid || portSource == null
                || source.Token != null && !DocumentTokens().Contains(source.Token)
                || source.Property != null && (Document is not IPropertyOwner properties || !properties.Properties.Contains(source.Property)))
                return HGSessionCommandResult.Rejected;
            if (!IsCurrentRegistry(registry)) return HGSessionCommandResult.StaleGeneration;
            if (!registry.TryGet(inputKey, out HGPort input) || !input.IsInput || input.InputSlot == null
                || input.InputSlot is PropertySlotBase || input.Binding is IHGListAppendBinding || !Owns(input.InputSlot))
                return HGSessionCommandResult.Rejected;
            var shared = InspectObjects();
            return Apply(() =>
            {
                var node = new GraphNode();
                source.Apply(node, shared);
                created = node.EnsureId();
                node.Mode = GraphNodeMode.Composition;
                var acceptance = HGPortConnection.CheckInputSource(input, portSource(node), Generation);
                if (acceptance != HGPortConnectionResult.Allowed)
                    throw new InvalidOperationException("The slot does not accept this source: " + acceptance);
                GraphNode previous = input.InputSlot.Node;
                List<GraphNode> orphanPool = FindOrphanPool(input.InputSlot);
                input.InputSlot.SetNode(node);
                ReturnUnreferenced(previous, orphanPool);
            });
        });
        nodeId = result == HGSessionCommandResult.Changed ? created : null;
        return result;
    }

    /// <summary>Copies only selected carriers; internal edges survive, boundary slots clear, definitions stay shared.</summary>
    public HGSessionCommandResult DuplicateNodes(IReadOnlyList<GraphNode> sources, string scope,
        UnityEngine.Vector2 offset, out IReadOnlyList<string> nodeIds)
    {
        var created = new List<string>();
        var result = Guard(() =>
        {
            if (sources == null || sources.Count < 1 || sources.Count > 64 || !GroupScopes().ContainsKey(scope)
                || !FiniteCoordinate(offset.x) || !FiniteCoordinate(offset.y)) return HGSessionCommandResult.Rejected;
            var selection = new HashSet<GraphNode>(sources);
            if (selection.Count != sources.Count || sources.Any(node => node == null || string.IsNullOrEmpty(node.Id) || !IsDocumentOwned(node))
                || sources.Select(node => node.Id).Distinct().Count() != sources.Count) return HGSessionCommandResult.Rejected;
            var ownedNodes = InspectObjects().OfType<GraphNode>().ToArray();
            if (sources.Any(node => ownedNodes.Count(other => other.Id == node.Id) != 1)) return HGSessionCommandResult.Rejected;
            foreach (var node in sources)
                if (node.HasPos && (!FiniteCoordinate(node.Pos.x + offset.x) || !FiniteCoordinate(node.Pos.y + offset.y)))
                    return HGSessionCommandResult.Rejected;
            var pool = scope == RootGroupScope ? Document.Orphans
                : DocumentTokens().Single(token => token != null && TokenGroupScope(token) == scope).Orphans;
            return Apply(() =>
            {
                foreach (var copy in CloneNodesIntoPool(sources, pool, offset)) created.Add(copy.Id);
            });
        });
        nodeIds = result == HGSessionCommandResult.Changed ? created.AsReadOnly() : Array.Empty<string>();
        return result;
    }

    private List<GraphNode> CloneNodesIntoPool(IReadOnlyList<GraphNode> sources, List<GraphNode> pool, UnityEngine.Vector2 offset)
    {
        if (sources.Count == 0) return new List<GraphNode>();
        var copies = HGModel.CloneSubgraph(sources, out var roots);
        if (copies == null || copies.Count != sources.Count) throw new InvalidOperationException("Selected node cloning failed.");
        foreach (var copy in copies)
        {
            copy.EnsureId();
            if (copy.HasPos) copy.Pos += offset;
        }
        foreach (var root in roots) pool.Add(root);
        // Cycles have no parentless root; keep one reachable entry per otherwise detached component.
        foreach (var copy in copies)
            if (!IsDocumentOwned(copy)) pool.Add(copy);
        return copies;
    }

    public HGSessionCommandResult CreateDefinition(bool property, Type type, string name, out string definitionId)
    {
        string created = null;
        var result = Guard(() =>
        {
            if (type == null || type.IsAbstract || type.ContainsGenericParameters || string.IsNullOrWhiteSpace(name))
                return HGSessionCommandResult.Rejected;
            if (property ? Document is not IPropertyOwner : Document is not ITokenOwner)
                return HGSessionCommandResult.Rejected;
            return Apply(() =>
            {
                var model = AuthoringModel();
                if (property)
                {
                    var scope = ((IPropertyOwner)Document).Properties;
                    var item = model.CreateProperty(scope, type, out string error);
                    if (item == null || !model.RenameProperty(item, name, scope, out error))
                        throw new InvalidOperationException(error);
                    created = item.Id;
                }
                else
                {
                    var scope = ((ITokenOwner)Document).Tokens;
                    var item = model.CreateToken(scope, type, out string error);
                    if (item == null || item.IsObsolete || !model.RenameToken(item, name, scope, out error))
                        throw new InvalidOperationException(error ?? "Token declaration is obsolete.");
                    created = item.Id;
                }
            });
        });
        definitionId = result == HGSessionCommandResult.Changed ? created : null;
        return result;
    }

    private bool OwnsDefinition(object definition)
        => definition is GraphToken token && DocumentTokens().Contains(token)
            || definition is GraphProperty property && Document is IPropertyOwner owner && owner.Properties.Contains(property);

    public HGSessionCommandResult RenameDefinition(object definition, string name) => Guard(() =>
    {
        if (!OwnsDefinition(definition) || string.IsNullOrWhiteSpace(name)) return HGSessionCommandResult.Rejected;
        string previous = definition is GraphToken token ? token.Name : ((GraphProperty)definition).Name;
        if (previous == name.Trim()) return HGSessionCommandResult.NoChange;
        return Apply(() =>
        {
            var model = AuthoringModel();
            string error;
            bool renamed = definition is GraphToken item
                ? model.RenameToken(item, name, ((ITokenOwner)Document).Tokens, out error)
                : model.RenameProperty((GraphProperty)definition, name, ((IPropertyOwner)Document).Properties, out error);
            if (!renamed) throw new InvalidOperationException(error);
        });
    });

    public HGSessionCommandResult DuplicateDefinition(object definition, out string definitionId)
    {
        string created = null;
        var result = Guard(() =>
        {
            if (!OwnsDefinition(definition)) return HGSessionCommandResult.Rejected;
            return Apply(() =>
            {
                var model = AuthoringModel();
                string error;
                created = definition is GraphToken token
                    ? model.DuplicateToken(token, ((ITokenOwner)Document).Tokens, out error)?.Id
                    : model.DuplicateProperty((GraphProperty)definition, ((IPropertyOwner)Document).Properties, out error)?.Id;
                if (created == null) throw new InvalidOperationException(error);
            });
        });
        definitionId = result == HGSessionCommandResult.Changed ? created : null;
        return result;
    }

    public HGSessionCommandResult DeleteDefinition(object definition) => Guard(() =>
    {
        if (!OwnsDefinition(definition)) return HGSessionCommandResult.Rejected;
        var carriers = InspectObjects().OfType<GraphNode>().ToArray();
        return Apply(() =>
        {
            var model = AuthoringModel();
            if (definition is GraphToken token) model.DeleteToken(token, ((ITokenOwner)Document).Tokens, carriers);
            else model.DeleteProperty((GraphProperty)definition, ((IPropertyOwner)Document).Properties, carriers);
        });
    });

    /// <summary>設定 Property 的值庫、Key 與初始內容；setStore／setKey 為 false 時該項不動。key 為空＝沿用名稱。</summary>
    public HGSessionCommandResult ConfigureProperty(GraphProperty property, bool setStore, GraphStore store, bool setKey, string key,
        bool setInitial, object initial) => Guard(() =>
    {
        if (!OwnsDefinition(property) || property.Slot == null) return HGSessionCommandResult.Rejected;
        Type type = property.ResultType;
        if (setInitial && (type == null || (initial == null ? type.IsValueType : !type.IsInstanceOfType(initial))))
            return HGSessionCommandResult.Rejected;
        string keyAfter = string.IsNullOrWhiteSpace(key) ? null : key.Trim();
        string keyBefore = property.HasExplicitKey ? property.Key : null;
        bool storeChanged = setStore && property.Store != store;
        bool keyChanged = setKey && !string.Equals(keyBefore, keyAfter, StringComparison.Ordinal);
        if (!storeChanged && !keyChanged && (!setInitial || Equals(initial, property.InitialValue)))
            return HGSessionCommandResult.NoChange;
        return Apply(() =>
        {
            if (storeChanged) property.Store = store;
            if (keyChanged) property.Key = keyAfter;
            if (setInitial) property.SetInitialValue(GraphDeepCopy.Copy(initial));
        });
    });

    /// <summary>Only mutable, serialized Slot lists are writable; definition and orphan libraries use dedicated commands.</summary>
    public static Type SlotListElementType(IList items)
    {
        if (items == null || items.IsFixedSize || items.IsReadOnly) return null;
        Type type = items.GetType();
        if (!type.IsGenericType || type.GetGenericTypeDefinition() != typeof(List<>)) return null;
        Type element = type.GetGenericArguments()[0];
        return typeof(GraphSlotBase).IsAssignableFrom(element) && !element.IsAbstract && !element.ContainsGenericParameters
            && element.GetConstructor(Type.EmptyTypes) != null ? element : null;
    }

    public HGSessionCommandResult InsertSlot(IList items, int index) => Guard(() =>
    {
        Type type = SlotListElementType(items);
        if (type == null || !InspectObjects().Any(value => ReferenceEquals(value, items)) || index < 0 || index > items.Count)
            return HGSessionCommandResult.Rejected;
        return Apply(() => items.Insert(index, Activator.CreateInstance(type)));
    });

    public HGSessionCommandResult RemoveSlot(IList items, int index) => Guard(() =>
    {
        if (SlotListElementType(items) == null || !InspectObjects().Any(value => ReferenceEquals(value, items))
            || index < 0 || index >= items.Count) return HGSessionCommandResult.Rejected;
        GraphNode source = (items[index] as GraphSlotBase)?.Node;
        var pool = FindOrphanPool(items);
        return Apply(() => { items.RemoveAt(index); ReturnUnreferenced(source, pool); });
    });

    public HGSessionCommandResult MoveSlot(IList items, int from, int to) => Guard(() =>
    {
        if (SlotListElementType(items) == null || !InspectObjects().Any(value => ReferenceEquals(value, items))
            || from < 0 || from >= items.Count || to < 0 || to >= items.Count) return HGSessionCommandResult.Rejected;
        if (from == to) return HGSessionCommandResult.NoChange;
        return Apply(() => { object item = items[from]; items.RemoveAt(from); items.Insert(to, item); });
    });

    public IReadOnlyList<object> AvailableRootKeys()
        => (context.Profile?.RootAdapter ?? HGModel.HGDocumentRootAdapter.Instance).RootKeys(Document, Owner);
    public IReadOnlyList<HGRootGroupView> ReadRootGroups() => AuthoringModel().ReadRootGroups();

    public HGSessionCommandResult AddRoot(object key) => Guard(() =>
    {
        if (!AvailableRootKeys().Contains(key)) return HGSessionCommandResult.Rejected;
        var model = AuthoringModel();
        if (model.HasRoot(key)) return HGSessionCommandResult.NoChange;
        return Apply(() => { if (model.AddRoot(key) == null) throw new InvalidOperationException("Root creation failed."); });
    });

    public HGSessionCommandResult RemoveRoot(object root) => Guard(() =>
    {
        var model = AuthoringModel();
        var group = model.ReadRootGroups().FirstOrDefault(item => ReferenceEquals(item.Root, root));
        if (group == null) return HGSessionCommandResult.Rejected;
        var children = new HashSet<GraphNode>();
        CollectDirectChildren(root, children, new HashSet<object>(ReferenceComparer.Instance));
        return Apply(() =>
        {
            model.RemoveRoot(group);
            if (model.ReadRootGroups().Any(item => ReferenceEquals(item.Root, root)))
                throw new InvalidOperationException("Root removal was rejected.");
            foreach (var node in children) ReturnUnreferenced(node);
        });
    });
}
}
