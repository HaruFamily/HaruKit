# GraphKit

原 Node 畫布直接支援多層 Slot 巢狀與動作清單：相容 Node 可拖入槽內、清單可新增動作與跨清單插入，不需要切換流程介面。沿用原生欄位、復原及保存；共用／跨群組來源保留引用。深度、資料保留及操作限制見 [維護手冊](Documentation~/Maintenance.md#原畫布的巢狀-node-與動作清單)。Unity 操作與畫面仍待驗收。

可選 MCP 保留流程查詢／命令、背景幾何與草稿保護，見 [MCP 手冊](Documentation~/Mcp/Maintenance.md)。

非視窗組圖可用 `HGDocumentSession.SetPropertyTarget` 選擇或清除 Property 寫入目標，保留讀取者並支援 Undo；MCP 對應操作見同一手冊。

目前套件版本：`1.3.0`（Unity 2021.3 以上）。

> **使用 AI Agent 修改或串接本套件前，請要求它先閱讀並遵守 [`Documentation~/Maintenance.md`](Documentation~/Maintenance.md)（維護手冊）。**
> 可以直接對 Agent 說：「先讀 GraphKit 的維護手冊，照裡面的規則做。」
> 透過 UPM 安裝時，手冊位於 `Library/PackageCache/com.harufamily.dependencycore.graphkit@<hash>/Documentation~/Maintenance.md`。`Library/` 通常被 `.gitignore` 排除，Agent 的搜尋工具可能找不到，請把路徑直接告訴它，或把下方的[路由範本](#給-agent-的路由範本)貼進專案的 `CLAUDE.md`／`AGENTS.md`。

GraphKit 是**沒有領域語意**的序列化節點圖框架。它提供節點載體、圖層契約、`[HG*]` 節點屬性、深層複製、診斷資料，以及完整的 IMGUI 節點編輯器。它**不排程、不求值節點**；可選的執行觀察只記錄使用端回報的執行狀態。

任何領域都可以用一個序列化欄位或明確的 `HGDocumentBinding<TDocument>` 暴露 `IGraphDocument` 來使用這個編輯器。目前的使用端是 [LogicGraph](../../Framework/LogicGraph) 與 [AssetPipeline](../../Tools/AssetPipeline)，但兩者都不是必要依賴。

## 功能

- **唯讀文件快照**：`HGDocumentInspection.Capture` 讀完整序列化圖，保留共用引用、清單順序、庫與版面，不開編輯交易或執行清理。回傳資料與來源脫離，外部資產保留引用；完整性及來源限制見維護手冊 §6.3。

- **清晰節點名稱**：來源選單以 Label 與分類呈現，類名和說明放 Tooltip；可用中文名稱或 class 名稱搜尋。畫布標題同樣提供類名提示。

- **大圖編輯**：畫面外節點剔除、幾何與連線快取、索引式排版。Editor Profiler 可用 `GraphKit.BuildGraph`／`GraphKit.DrawCanvas` 分別觀察建圖與互動耗時；輸入焦點與快取邊界見維護手冊 §5.1。
- **全圖總覽**：`F` 依圖大小自動縮放，滾輪採比例式縮放。低於 30% 顯示簡化總覽；單擊節點查看說明，雙擊回到 100% 並置中編輯。
- **Token／Asset 導航**：開啟時移到 HEAD 起點；從畫布節點進入，返回時還原進入前的位置與縮放。從庫或其他入口開啟則只定位起點。
- **Tab 內容邊界**：作用中頁籤與內容同底色，相接處開口連成一塊，低對比細框圈住內容與短頁留白；未選頁籤較暗。內容縮排一層，Foldout 維持輕量中性標題與導引線。文字使用一般字重；裝飾都在既有 Rect 內，不增加間距或改動 Grid 高度。
- **單一節點載體 `GraphNode`**：保存 Id、座標、備註、停用狀態，以及五種內容之一：空、內嵌內容、共用資產、具名 Token、Property。換來源時保留 Id、座標和所有連入線。
- **具名 Token `GraphToken`**：有自己的畫布與候選池；引用它的節點存物件參照，不存名字字串。
- **明確 Token 宣告**：新增選單列出 Slot 配對的具體 Token。開圖時自動從工作副本清除過時 Token、斷開引用並保留來源節點到候選池；標記未儲存，存檔才寫回。詳見維護手冊 §3.3。
- **公式族配對與資產輸入**：Token 選單由 Slot.TokenType 配對產生；FormulaFamily 快取反向族索引並拒絕歧義。IFormulaGraphAsset 保存完整 Input，Union 設定／常數會隨資產保存與 Undo，不只保存根節點。
- **Property `GraphProperty`**：圖內的具名可寫儲存定義，放在變數庫。值存在它指定的值庫資產 `GraphStore` 裡，以（族, Key）為鍵、只留在記憶體；多張圖指定同一個值庫與 Key 就共用同一格。讀取不觸發寫入者，讀後寫回不算循環。
- **非泛型契約**：`IGraphDocument`、`IGraphHead`、`IOrphanPool`、`ITokenOwner`、`IPropertyOwner` 等，讓編輯器不必認識使用端型別。文件以 `HGCapabilities` 宣告要啟用哪些庫。
- **Root 顯示名稱**：文件可選提供 `IGraphRootKeyDisplay`，讓建立選單與下拉顯示友善名稱，同時保留原始識別值；enum 的 `[HGLabel]` 名稱解析可使用 `HGEnumLabels`。規則見維護手冊 §3.4、§6.4。
- **零欄位的 Slot 基底**：`FormulaSlotBase`、`ActionSlotBase`、`PropertySlotBase` 沒有序列化欄位，使用端加泛型子類不會改變序列化格式。
- **多族輸入**：`UnionSlotBase` 描述單一來源的 2～5 族接收；支援選族常數框、接線與換來源，結果轉換由執行層負責。
- **Slot 內建設定**：預設值固定在主列；Slot 的額外序列化值欄位標記 `[HGSlotSetting]`，由左側箭頭展開。一般 Slot 與 Union 共用，收合狀態隨圖保存，支援 Undo／Redo。用法與限制見維護手冊 §6.4。
- **候選目錄快取**：欄位、選單與不同 Graph 共用唯讀候選；動態來源以 `[HGCatalog("ID", RevisionMember = nameof(Revision))]` 提供版本，改版才重新列舉。未指定版本的固定來源保留至 Domain Reload。版本與失敗處理契約見維護手冊 §5.7。
- **公式族**：族身分是具體 Slot 型別；可選擇開放「結果型別相容」的跨族接收，並用黑名單排除。提供 Formula 與 Token／Property 宣告 Slot 的共用接收政策，由使用端的 `Accepts*` 接入；寫入仍須同族。
- **`GraphDeepCopy`**：保留多型 `SerializeReference`、共享參照、循環與 Unity 物件引用。
- **編輯器**：工作副本編輯、未完成內容保存、手動驗證、Undo／Redo、左右可停駐的 Token 庫／變數庫／資產庫、遺失型別自動清理、執行觀察與 Hold。不依賴 Odin。
- **移除欄位保留節點**：刪除時機頭端或清單項目只解除該處引用，已連接的節點與子樹留在原位；共用接線保留，支援 Undo／Redo。
- **資產庫位置**：從資產庫標題的「選資料夾…／資料夾」設定，可直接選擇在對話框中新建的 Assets 子資料夾；再次開啟從目前位置開始，設定結果在視窗提示。
- **節點內欄位分組**：`[HGFoldout("群組")]` 可同時展開多組；`[HGTab("頁名")]` 一次顯示一頁欄位，保留來源 Node 供跨頁接線。Group 只隱藏直接成員；兩者都在可見端用淡出虛線提示隱藏的關係，不影響執行。用法與限制見維護手冊 §5.4、§6.4。
- **跨頁殘影去重**：同一父節點、同一來源 Port 優先顯示實線；只有隱藏頁引用時合併成一段殘影，避免重疊加粗。
- **收合連線合併**：同一 List／Foldout 的代表接點連到同一 Port 時只畫一條，實線優先；不同目標才扇形散開。代表多筆引用的線需展開後逐筆斷線。
- **兩種接點外觀**：普通 Port 是可接線的圓形；收合 List／Foldout 的彙整出口是邊界短豎線，純顯示、不接受接線或整批子樹切換。清單先按「＋ 新增」，再由元素的普通 Port 接線。
- **巢狀欄位群組**：用 `/` 指定路徑。`[HGTab("基本"), HGFoldout("基本/進階")]` 是 Tab 包 Foldout；`[HGFoldout("設定"), HGTab("設定/基本")]` 是 Foldout 包 Tab。同一 class 的欄位即可組合，descriptor 的 `tab:`／`foldout:` 同樣適用。未宣告的中間群組預設 Foldout，同父路徑的頁面共用一條 Tab 列。
- **Tab 標題版面**：預設置中、自動分配完整格子；用 `[HGTab("基本", Width = 4, Alignment = TextAnchor.MiddleLeft)]` 指定格數。未指定頁平分剩餘格子，餘格依頁面順序分配；超額時按需求比例取整，一列連每頁一格都放不下時換行。起點與寬度都對齊節點格線，整體寬度使用 `HGNode.Width`。
- **診斷欄位定位**：點 Console 訊息會展開必要的 Group、HGTab、Foldout 與 List，置中並短暫高亮出錯欄位；一般節點定位維持原本的分頁瀏覽狀態。詳見維護手冊 §5.5。

## Requirements

- Unity 2021.3 或更新版本

不需要其他外部套件。Editor 組件只引用 Runtime 組件。

## Install

在 Unity Package Manager 加入這個 Git URL：

```
https://github.com/HaruFamily/HaruKit.git?path=/DependencyCore/GraphKit
```

或加進 `Packages/manifest.json`：

```json
{
  "dependencies": {
    "com.harufamily.dependencycore.graphkit": "https://github.com/HaruFamily/HaruKit.git?path=/DependencyCore/GraphKit"
  }
}
```

需要可重現的建置時，把 URL 釘在 tag 或 commit。

## 組件與命名空間

| 組件 | 平台 | 引用 |
|---|---|---|
| `HaruFamily.DependencyCore.GraphKit` | 全部 | — |
| `HaruFamily.DependencyCore.GraphKit.Editor` | Editor | `HaruFamily.DependencyCore.GraphKit` |

Runtime 型別在 `HaruFamily.DependencyCore.GraphKit`，Editor 型別在 `HaruFamily.DependencyCore.GraphKit.Editor`。**序列化型別的類別名、命名空間與組件名稱都是資料契約**，不要當成一般整理隨手改名。

## 快速開始

### 開啟一份文件

每個文件欄位使用一個型別化 binding，`documentId` 在 Owner 內保持穩定：

```csharp
var binding = new HGDocumentBinding<MyDocument>(
    "MyTool.GraphB",
    owner => ((MyOwner)owner).GraphB,
    (owner, document) => ((MyOwner)owner).GraphB = document,
    MyDocument.Create);

HaruGraphWindow.OpenForDocument(owner, binding, extensions);
```

- 編輯器在清理遺失型別後 DeepCopy 出工作副本；存檔可寫回未完成內容，內容驗證不阻擋保存，取消則捨棄工作副本。版本衝突與複製／寫入失敗仍保留修改。
- 內容修改後保留上次診斷並標示「待重新驗證」，按「驗證」更新結果；純版面修改與一般存檔不清空診斷。剛驗證且內容未再變更時，存檔保留該次結果；其餘內容保存撤銷驗證，後續純版面保存不能恢復舊旗標。無未存修改時，手動驗證立即同步 Inspector 的驗證旗標。
- Ctrl+S 立即存檔；成功保存後 0.8 秒內放開 S 再按 Ctrl+S，執行驗證並存檔。驗證失敗仍保存內容並顯示錯誤。Console 的驗證結果與「有未儲存變更」分別呈現。
- 畫布按 A 聚焦全部可見節點，Space 聚焦目前選取的可見節點（多選一起框住）；平移後可按 Space 回到選取。未選節點時不移動，輸入文字時不攔截；Ctrl+A 全選、Ctrl+F 搜尋。
- 編譯或進出 Play Mode（Domain Reload）時，視窗會暫存綁定對象與未存修改，重載後自動接回；Undo 歷程不保留。以 `OpenForDocument` 接入的 Tool 要在 `[InitializeOnLoad]` 呼叫 `HaruGraphWindow.RegisterReloadResolver` 提供重建 binding 的解析器，否則重載後需從 Tool 重新開啟（未存修改會在重新開啟時還原）。
- 編輯中有未存修改時，在 Project／Hierarchy 點到無關的物件不會打斷編輯；沒有未存修改才回到閒置版型。存檔只寫編輯對象所在的資產檔。
- `HaruGraphWindow.OpenFor(owner)` 是舊的便利入口，只接受恰好有一個 `IGraphDocument` 欄位的 Owner。
- Setter 只能指派傳入的文件引用。需要偵測「同一個文件實例被外部原地修改」時，在 binding 提供無副作用的 `readRevision`。

### 不開視窗編輯

```csharp
if (HGDocumentSession<MyDocument>.TryOpen(owner, binding, out var session))
{
    var ports = session.CreatePortRegistry();
    ports.AddInput(inputKey, inputSlot, inputPolicy, inputPresentation);
    ports.AddOutput(outputKey, outputSource, outputPolicy, outputPresentation);
    if (session.Connect(ports, outputKey, inputKey) == HGSessionCommandResult.Changed)
        session.Commit();
}
```

registry 只對所屬 session 的目前版次有效；每次成功的命令、Undo、Redo、Commit、Cancel 之後都要重建。操作實際視窗時改用 `window.GetDocumentCommands()` 取得的 `HGWindowSession`。

`SetSlotDefault` 依 `DefaultEditType` 編輯一般 Formula 或 Union 的外層預設值，支援 Undo／Redo；不切換 Union 分支。Property 宣告使用專屬設定命令，詳見維護手冊「非視窗 Session 的組圖命令」。

清單新增：`ports.AddListAppend(key, list, elementType, ownerNode, presentation)` 在清單標題登記新增接點，`session.Connect(ports, outputKey, key)` 會在清單尾端新增一項並接上來源（一步 Undo）。只收元素是 Slot（PropertySlot 除外）的可增刪清單；`ownerNode` 是清單所在節點的載體，用來擋循環，根上的清單傳 `null`。視窗中這顆接點自動出現在 `Query()` 快照，同樣以 `Connect` 使用。

### 擴充點

| 需求 | 入口 |
|---|---|
| 自訂 Port 或 Port 別名 | `IHGEditorExtensionProvider` 與 `HGPortBuildContext` |
| 自訂節點欄位描述 | `IHGEditorMetadataProvider` 與 `HGNodeDescriptor` |
| 自訂值型別的輸入框 | `HGValueDrawer<T>` |
| 領域驗證規則 | `IHGEditorDiagnosticProvider`，或 Runtime Owner 實作 `IGraphDomainDiagnostics` |
| 執行觀察與 Hold | `IGraphExecutionDocument`、`GraphExecutionSession` |

各擴充點的規則與限制見[維護手冊](Documentation~/Maintenance.md) §6。

完整資產副本換身分時，可用 `GraphNodeGroup.SetScope` 調整副本的畫布歸屬並保留群組內容；保存、合法 scope 與交易由呼叫端管理。

唯讀快照明確保存群組 Rect 的位置及有正負號的尺寸，供版面預覽與內容指紋使用。

### 節點屬性

```csharp
[Serializable]
[HGNode("If", "條件為真回 A，否則回 B", "分流")]
public class IntIf : MyIntFormula
{
    [HGLabel("條件"), HGDescription("為真時採用 True 分支")]
    public MyBoolSlot condition = new MyBoolSlot(true);
}
```

`[HGNode]` 不會繼承，每個具體型別都要自己標。Slot 族用 `[HGKind(name, group, priority)]` 決定在建立選單中的名稱、分類與排序。

## 測試

`Editor/Tests/` 涵蓋 Port 模型、公開 API 的非視窗與視窗命令、descriptor 與 drawer、診斷、提交、來源替換、節點刪除，以及執行觀察與 Hold。在 Unity Test Runner 以 EditMode 執行；從 UPM 安裝時，要把 `com.harufamily.dependencycore.graphkit` 加進 `manifest.json` 的 `testables`。

手勢、版面與資產序列化來回仍需要在 Unity 專案中實際操作確認。

## 給 Agent 的路由範本

把下面這段貼進使用端專案的 `CLAUDE.md` 或 `AGENTS.md`，Agent 才會在修改前讀到手冊：

```markdown
## HaruKit 套件
修改或串接下列套件前，先讀對應的維護手冊並遵守：
- GraphKit：`Library/PackageCache/com.harufamily.dependencycore.graphkit@*/Documentation~/Maintenance.md`
- LogicGraph：`Library/PackageCache/com.harufamily.framework.logicgraph@*/Documentation~/Maintenance.md`
- AssetPipeline：`Library/PackageCache/com.harufamily.tools.assetpipeline@*/Documentation~/Maintenance.md`
（以 `file:` 或 submodule 引用時，改成實際的套件資料夾路徑。）
```

## AI / MCP

GraphKit includes optional AI graph tools and a portable skill. Install GraphKit once, then use **HaruFamily → GraphKit → AI and MCP Setup** to install the bridge if needed and export the skill. Without MCP for Unity the graph editor still works. Do not install the retired separate GraphMcp package alongside this version. See [installation and upgrade](Documentation~/Mcp/Installation.md).

混合式流程的使用端適用範圍、Test Runner 篩選及人工驗收清單見 [混合式流程驗收](Documentation~/HybridFlowValidation.md)。靜態檢查、協定測試與真實畫面證據須分開記錄。
