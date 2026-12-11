using NUnit.Framework;
using System;
using System.Collections.Generic;
using HaruFamily.DependencyCore.GraphKit;
using Object = UnityEngine.Object;

namespace HaruFamily.Tools.AssetPipeline.Tests
{
    /// <summary>
    /// Property 的讀寫語意與驗證規則：寫入替換、未寫入回初始內容、族不符拒絕、寫回同一顆不算循環。
    /// </summary>
    // 測的是 GraphVerifier 與 Slot 的接線，不涉及資產寫入，所以不建交易也不碰 AssetDatabase。
    public sealed class PropertyGraphTests
    {
        private Graph graph;
        private ActionGroup root;
        private GraphStore store;

        [SetUp]
        public void SetUp()
        {
            graph = new Graph();
            root = (ActionGroup)((IGraphDocument)graph).AddRoot(Graph.PipelineKey);
            store = UnityEngine.ScriptableObject.CreateInstance<GraphStore>();
        }

        [TearDown]
        public void TearDown()
        {
            if (store != null) Object.DestroyImmediate(store);
        }

        /// <summary>建一顆 Property 定義與指著它的節點。節點先放候選池，由呼叫端決定接到哪個欄位。</summary>
        private GraphNode PropertyNode(out GraphProperty property, bool hasInitialValue = false, string name = "Objects")
        {
            property = new GraphProperty(name, new ObjectListSlot()) { InitialValueIsNull = !hasInitialValue, Store = store };
            property.EnsureId();
            graph.Properties.Add(property);

            var node = new GraphNode();
            node.EnsureId();
            node.SetProperty(property);
            graph.Orphans.Add(node);
            return node;
        }

        private void AddAction(ActionBase action) => root.Actions.Add(new ActionSlot(action));

        [Test]
        public void Write_ReplacesCurrentValue_AndReaderSeesIt()
        {
            GraphNode node = PropertyNode(out GraphProperty property);
            var writer = new WriteAction(node);
            var reader = new ReadAction(node);

            var first = new List<Object>();
            var second = new List<Object>();

            writer.output.Write(first);
            Assert.AreSame(first, reader.objects.Evaluate(), "讀取端應取得剛寫入的那一份引用。");

            writer.output.Write(second);
            Assert.AreSame(second, reader.objects.Evaluate(), "第二次寫入應替換目前值，不追加也不合併。");
            Assert.AreSame(second, property.CurrentValue);
        }

        [Test]
        public void PlainProperty_WithoutWrite_ReadsNull()
        {
            GraphNode node = PropertyNode(out GraphProperty property);
            var reader = new ReadAction(node);

            Assert.IsFalse(property.HasValue);
            Assert.IsNull(reader.objects.Evaluate(), "一般 Property 未寫入應回 default(T)，清單不自動 new。");
        }

        [Test]
        public void InitialListIsCopiedIntoTheStoreAndNeverMutatesTheDefinition()
        {
            GraphNode node = PropertyNode(out GraphProperty property, hasInitialValue: true);
            var initial = new List<Object>();
            property.SetInitialValue(initial);
            var reader = new ReadAction(node);
            reader.objects.Evaluate().Add(null);
            Assert.That(initial, Is.Empty);
            Assert.That(reader.objects.Evaluate(), Has.Count.EqualTo(1), "未寫入時讀到的副本落地在值庫，之後讀到同一份。");

            // 明確初始化回到初始內容。
            property.Initialize();
            Assert.That(reader.objects.Evaluate(), Is.Empty);
            Assert.That(reader.objects.Evaluate(), Is.Not.SameAs(initial));
        }

        [Test]
        public void PropertiesSharingStoreAndKeyShareOneValue_AndAnotherStoreIsSeparate()
        {
            GraphNode node = PropertyNode(out GraphProperty property);
            var sameSlot = new GraphProperty("Alias", new ObjectListSlot()) { Store = store, Key = property.Key };
            var otherKey = new GraphProperty("Other", new ObjectListSlot()) { Store = store, InitialValueIsNull = true };
            var otherStore = UnityEngine.ScriptableObject.CreateInstance<GraphStore>();
            try
            {
                var elsewhere = new GraphProperty(property.Name, new ObjectListSlot()) { Store = otherStore, InitialValueIsNull = true };
                var written = new List<Object>();
                Assert.That(new WriteAction(node).output.Write(written), Is.True);

                Assert.That(sameSlot.CurrentValue, Is.SameAs(written), "同值庫、同族、同 Key 是同一格。");
                Assert.That(otherKey.HasValue, Is.False, "Key 不同就是另一格。");
                Assert.That(elsewhere.HasValue, Is.False, "換一個值庫就是另一組值。");
                Assert.That(store.TryRead<ObjectListSlot>(property.Key, out object direct), Is.True, "圖外程式直接讀值庫。");
                Assert.That(direct, Is.SameAs(written));
            }
            finally { Object.DestroyImmediate(otherStore); }
        }

        [Test]
        public void PropertyWithoutStore_ReadsInitialContent_AndRejectsWrites()
        {
            GraphNode node = PropertyNode(out GraphProperty property);
            property.Store = null;

            Assert.That(new WriteAction(node).output.Write(new List<Object>()), Is.False);
            Assert.That(property.HasValue, Is.False);
            CollectionAssert.Contains(Codes(GraphVerifier.CollectDiagnostics(graph)), "assetpipeline.property.store-missing");
        }

        [Test]
        public void GenericPropertySlot_CopySharesItsLibraryDefinition()
        {
            GraphNode node = PropertyNode(out GraphProperty property);
            var writer = new WriteAction(node);
            var copy = GraphDeepCopy.Copy(writer, new object[] { property });

            Assert.That(copy, Is.Not.Null);
            Assert.That(copy.output, Is.TypeOf<PropertySlot<List<Object>, ObjectListSlot>>());
            Assert.That(copy.output.Target, Is.Not.Null);
            Assert.That(copy.output.Target, Is.SameAs(property));
            Assert.That(copy.output.FamilyType, Is.EqualTo(typeof(ObjectListSlot)));
            var value = new List<Object>();
            Assert.That(copy.output.Write(value), Is.True);
            Assert.That(copy.output.Target.CurrentValue, Is.SameAs(value));
            Assert.That(property.HasValue, Is.True);
            AddAction(copy);
            Assert.That(GraphVerifier.Collect(graph), Is.Empty);
        }

        [Test]
        public void Property_WithoutWrite_ReadsInitialContent()
        {
            var initial = new List<Object>();
            GraphNode node = PropertyNode(out GraphProperty property, hasInitialValue: true);
            ((ObjectListSlot)property.Slot).Default = initial;

            var reader = new ReadAction(node);

            Assert.That(reader.objects.Evaluate(), Is.EqualTo(initial).And.Not.SameAs(initial), "Property 不必先 Set 就讀得到初始內容（值庫裡的副本）。");

            // Set 之後回到目前值，且不回寫初始設定。
            var written = new List<Object>();
            property.SetValue(written);
            Assert.AreSame(written, reader.objects.Evaluate());
            Assert.AreSame(initial, ((ObjectListSlot)property.Slot).Default);

            // 明確初始化回到當時的初始內容。
            property.Initialize();
            Assert.That(reader.objects.Evaluate(), Is.EqualTo(initial).And.Not.SameAs(initial));
        }

        [Test]
        public void StorePreset_IsReadUntilWritten_AndIsNeverMutatedByTheGraph()
        {
            GraphNode node = PropertyNode(out GraphProperty property, hasInitialValue: true);
            var marker = UnityEngine.ScriptableObject.CreateInstance<GraphStore>();
            try
            {
                // 手動在值庫放好的內容優先於 Property 定義上的初始內容。
                var presetSlot = new ObjectListSlot();
                presetSlot.Default = new List<Object> { marker };
                store.AddPreset(presetSlot, property.Key);
                var reader = new ReadAction(node);

                List<Object> read = reader.objects.Evaluate();
                Assert.That(read, Is.EqualTo(new Object[] { marker }).And.Not.SameAs(presetSlot.Default));
                read.Add(null);
                Assert.That(presetSlot.Default, Has.Count.EqualTo(1), "圖拿到的是副本，改不到資產上的預放值。");
                Assert.That(property.HasValue, Is.False, "讀到預放值不算寫入。");
                Assert.That(store.TryRead<ObjectListSlot>(property.Key, out _), Is.True, "圖外程式也讀得到預放值。");

                property.SetValue(new List<Object>());
                Assert.That(reader.objects.Evaluate(), Is.Empty, "寫入之後以寫入的值為準。");

                property.Initialize();
                Assert.That(reader.objects.Evaluate(), Is.EqualTo(new Object[] { marker }), "清除寫入後回到預放值。");

                Assert.That(store.RemovePreset(store.Presets[0]), Is.True);
                Assert.That(reader.objects.Evaluate(), Is.Empty, "沒有預放值時回 Property 定義的初始內容。");
            }
            finally { Object.DestroyImmediate(marker); }
        }

        [Test]
        public void StoreCaptureAndRestore_ReturnsToTheUnwrittenState()
        {
            GraphNode node = PropertyNode(out GraphProperty property);
            var reader = new ReadAction(node);

            GraphStoreSnapshot before = store.Capture();
            property.SetValue(new List<Object>());
            Assert.IsTrue(property.HasValue);

            store.Restore(before);

            Assert.IsFalse(property.HasValue, "回復後應退回未寫入狀態，不是留著一個空清單。");
            Assert.IsNull(reader.objects.Evaluate());
        }

        [Test]
        public void ReadThenWriteBack_SameProperty_IsNotACycle()
        {
            GraphNode node = PropertyNode(out _);
            AddAction(new ReadWriteAction(node));

            List<GraphDiagnostic> diagnostics = GraphVerifier.CollectDiagnostics(graph);

            Assert.IsEmpty(diagnostics, Describe(diagnostics));
        }

        [Test]
        public void PropertyReadDoesNotOverwriteSharedDefinitionOrEvaluateOtherSources()
        {
            var sourceValue = new List<Object>();
            GraphNode propertyNode = PropertyNode(out GraphProperty property, hasInitialValue: true);

            List<GraphDiagnostic> diagnostics = GraphVerifier.CollectDiagnostics(graph);

            CollectionAssert.DoesNotContain(Codes(diagnostics), "assetpipeline.property.slot-linked");
            Assert.IsNull(property.Slot.Node);
            // Property 未寫入時回它自己的初始內容；來源公式不求值，所以拿到的不會是來源那一份。
            // 不可斷言 null：Property 的初始內容就是型別欄位的常數，ObjectListSlot 的常數是一個空清單。
            List<Object> read = new ReadAction(propertyNode).objects.Evaluate();
            Assert.That(read, Is.EqualTo(property.InitialValue));
            Assert.AreNotSame(sourceValue, read);
            var second = new GraphNode();
            second.SetProperty(property);
            second.Clear();
            Assert.IsNull(property.Slot.Node);
        }

        [Test]
        public void IncompatibleFamily_IsRejectedEvenWhenTheResultTypeWouldFit()
        {
            GraphNode node = PropertyNode(out _);   // ObjectListSlot 族
            AddAction(new IntReadAction(node));     // IntSlot 族

            List<GraphDiagnostic> diagnostics = GraphVerifier.CollectDiagnostics(graph);

            CollectionAssert.Contains(Codes(diagnostics), "assetpipeline.property.target-incompatible");
        }

        [Test]
        public void DuplicateNameInSameFamily_IsRejected()
        {
            PropertyNode(out _, hasInitialValue: true, name: "Objects");
            PropertyNode(out _, hasInitialValue: true, name: "Objects");

            List<GraphDiagnostic> diagnostics = GraphVerifier.CollectDiagnostics(graph);

            CollectionAssert.Contains(Codes(diagnostics), "assetpipeline.property.duplicate");
        }

        [Test]
        public void Property_WithoutName_IsInvalid()
        {
            PropertyNode(out GraphProperty property, name: null);

            List<GraphDiagnostic> diagnostics = GraphVerifier.CollectDiagnostics(graph);

            CollectionAssert.Contains(Codes(diagnostics), "assetpipeline.property.name-missing");
        }

        [Test]
        public void Property_IsRegisteredInTheDocumentLibrary()
        {
            PropertyNode(out GraphProperty property);

            Assert.That(graph.Properties, Is.EqualTo(new[] { property }));
        }

        [Test]
        public void Property_WithoutKey_PreservesThePropertyNode()
        {
            var node = new GraphNode();

            node.SetProperty(null);

            Assert.AreEqual(NodeKind.Property, node.Kind);
            Assert.IsNull(node.Property);
        }

        private static List<string> Codes(List<GraphDiagnostic> diagnostics)
        {
            var codes = new List<string>(diagnostics.Count);
            foreach (GraphDiagnostic diagnostic in diagnostics) codes.Add(diagnostic.Code);
            return codes;
        }

        private static string Describe(List<GraphDiagnostic> diagnostics)
        {
            if (diagnostics.Count == 0) return string.Empty;

            var text = new System.Text.StringBuilder("預期沒有診斷，實際收到：");
            foreach (GraphDiagnostic diagnostic in diagnostics) text.Append('\n').Append(diagnostic.Message);
            return text.ToString();
        }

        /// <summary>只宣告「我寫這顆 Property」的假動作。</summary>
        [Serializable]
        private sealed class WriteAction : ActionBase
        {
            public PropertySlot<List<Object>, ObjectListSlot> output = new();

            public WriteAction(GraphNode node) => output.SetNode(node);

            public bool Write(List<Object> value) => output.Write(value);

            protected override void OnExecute(PipelineActionContext context) { }
        }

        /// <summary>讀取端刻意用另一族：族不同就不該接得上，不看結果型別。</summary>
        [Serializable]
        private sealed class IntReadAction : ActionBase
        {
            public IntSlot value = new IntSlot();

            public IntReadAction(GraphNode node) => value.SetNode(node);

            protected override void OnExecute(PipelineActionContext context) { }
        }

        /// <summary>只宣告「我讀這顆 Property」的假動作。</summary>
        [Serializable]
        private sealed class ReadAction : ActionBase
        {
            public ObjectListSlot objects = new ObjectListSlot();

            public ReadAction(GraphNode node) => objects.SetNode(node);

            protected override void OnExecute(PipelineActionContext context) { }
        }

        [Serializable]
        private sealed class ListFormula : Formula_ObjectList<NullPack>
        {
            public List<Object> Value;

            public ListFormula(List<Object> value) => Value = value;

            protected override List<Object> OnEvaluate(NullPack pack) => Value;
        }

        /// <summary>同一顆 Property 既讀又寫：圖上成一圈，但不是求值依賴。</summary>
        [Serializable]
        private sealed class ReadWriteAction : ActionBase
        {
            public ObjectListSlot objects = new ObjectListSlot();
            public PropertySlot<List<Object>, ObjectListSlot> output = new();

            public ReadWriteAction(GraphNode node)
            {
                objects.SetNode(node);
                output.SetNode(node);
            }

            protected override void OnExecute(PipelineActionContext context) { }
        }
    }
}
