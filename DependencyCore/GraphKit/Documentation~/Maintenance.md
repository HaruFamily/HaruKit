# GraphKit 維護手冊

給 AI Agent 與維護者。修改、擴充 GraphKit，或在使用端串接它之前先讀完本檔，並遵守其中的規則。

## 0. 使用本手冊的規則

- 本檔只寫**現在成立**的事實與規則。程式碼是行為的證據；本檔與程式不一致時，先確認實際行為，再在同一個 commit 修正本檔或程式，不可挑方便的一邊照做。
- 改到本檔描述的行為、契約、檔案位置或限制時，**同一個 commit 更新本檔**。沒有更新手冊的行為修改視為未完成。
- 歷史、否決方案和改動理由不寫在這裡，寫進 commit 訊息或使用端專案的決策紀錄。
- 相關套件：LogicGraph（`Framework/LogicGraph/Documentation~/Maintenance.md`）、AssetPipeline（`Tools/AssetPipeline/Documentation~/Maintenance.md`）。改 GraphKit 契約時兩個使用端都要看。

## 1. 定位與邊界

GraphKit 是**沒有領域語意**的序列化節點圖：提供節點載體、圖層契約、`[HG*]` 屬性、DeepCopy、診斷資料，以及整套 IMGUI 節點編輯器 `HaruGraphWindow`。它**不排程、不求值、不決定節點做什麼**。

| 組件 | 平台 | 引用 |
|---|---|---|
| `HaruFamily.DependencyCore.GraphKit` | 全部 | 無 |
| `HaruFamily.DependencyCore.GraphKit.Editor` | Editor | GraphKit Runtime |
| `HaruFamily.DependencyCore.GraphKit.Editor.Tests` | Editor | 上面兩者 |

硬性邊界：

1. **GraphKit 不得引用 LogicGraph、AssetPipeline、UniTask 或任何使用端型別。** 依賴方向永遠是使用端 → GraphKit。
2. 目前有兩個使用端：LogicGraph（非同步、有時機）和 AssetPipeline（同步、Editor-only）。**只有其中一邊用得到的東西不要加進 GraphKit**；需要共用能力時補非泛型介面，不要把執行層型別拉進來。
3. 判斷「是不是某種圖資產」只走 `Runtime/Contracts/` 的介面（`IGraphAsset`、`IActionGraphAsset`），不可依賴執行層的具體基底類別。
4. 編輯器不引用 Odin 或其他 Inspector 外掛；節點語意只認 GraphKit 自己的 `[HG*]` 屬性。
5. Runtime 組件不可出現 `EditorWindow` 或 `UnityEditor` 相依。

## 2. 目錄地圖

| 路徑 | 內容 |
|---|---|
| `Runtime/Graph/` | `GraphNode`（載體）與 `NodeKind`、`GraphNodeContent` 與形狀基底、`GraphToken`、`GraphProperty`、`GraphSlotBase` 與 `FormulaSlotBase`／`ActionSlotBase`／`PropertySlotBase`、`NamedFormulaSlot`、`GraphDeepCopy`、`GraphExecution`（執行觀察）、`ReferenceComparer` |
| `Runtime/Contracts/` | `GraphContracts`（`IGraphHead`、`IOrphanPool`、`ITokenOwner`、`IPropertyOwner`、`IGraphDocument`、`HGCapabilities`、`ISequentialActionContainer`、`IGraphNodeOwner`、`ITypedFormulaNode`、`IGraphSink`、`IGraphExecutionDocument`、`IGraphViewStateOwner`／`GraphViewState`）、`GraphDiagnostics`、`AssetGraphSchema`、`ActionNodeAttribute`（`[HG*]` 屬性）、`IGraphOwner`、`IExternalTokenKeys` |
| `Editor/VisualEditor/Window/` | `HaruGraphWindow` 的 partial 檔，依責任分檔（見 §5） |
| `Editor/VisualEditor/Model/` | 工作副本與歷程 `HGModel`、焦點 `HGFocus`、建圖 `HGGraph`、Port `HGPort`、驗證 `HGValidator`、反射 `HGReflect`、提交守衛 `HGDocumentCommitGuard`、擴充 context、遺失型別定位 |
| `Editor/VisualEditor/Panels/` | 工具列、焦點列、Console、執行面板、Token 庫、變數庫、資產庫、引用清單 |
| `Editor/VisualEditor/Project/` | `HGTypeIndex`（可建立型別與選單）、資產索引與落點、Owner 索引、引用索引 |
| `Editor/VisualEditor/Public/` | `HGDocumentSession`（非視窗交易）與視窗命令 `HGWindowSession` |
| `Editor/VisualEditor/UI/` | 樣式與主題（`HGStyles`、`HGTheme`、`HGSkin`）、值欄位、就地改名、拖曳、庫內重排、確認框、節點狀態色 |
| `Editor/Tests/` | `HGPortTests`、`HGPublicConsumerTests`、`GraphExecutionTests`、`HGNestedSlotTests`、`HGOptionsTests`、`HGDocumentInspectionTests`、`HGAgentSetupTests`（見 §8） |

## 3. 核心模型

### 3.1 載體 `GraphNode`

畫面上一個節點＝資料裡一個 `GraphNode`。它保存 `Id`、座標、備註、停用旗標，以及**一種**內容：

| `NodeKind` | 值 | 內容 |
|---|---|---|
| `Empty` | 0 | 還沒選內容的空節點（可保存的未完成狀態，執行前須檢查） |
| `Inline` | 1 | 內嵌的具體節點內容（`GraphNodeContent`） |
| `Asset` | 2 | 共用資產 ScriptableObject |
| `Token` | 4 | 具名 Token 的引用（存物件參照，不存名字字串） |
| `Property` | 6 | 目前圖 Property 庫定義的單一引用 |

- **換來源＝換載體內容**：`SetBody`／`SetAsset`／`SetToken`／`SetProperty`／`Clear` 只換內容，`Id`、座標、備註和所有指向它的欄位都保留。不要用「新建一顆節點」來做換來源。
- **共用是結構性的**：多個 Slot 用 `[SerializeReference]` 指向同一個 `GraphNode` 就是共用；DeepCopy 保留共享與循環。
- 型別安全收在存取器：`GetBody<T>()`／`GetAsset<T>()` 型別不合回 null。載體本身非泛型。

### 3.2 Slot 與頭端

- 所有欄位共用非泛型基底 `GraphSlotBase`：`Node`／`SetNode` 與 `AcceptsBody`／`AcceptsAsset`／`AcceptsToken`／`AcceptsProperty`。
- `FormulaSlotBase`（求一個值）、`ActionSlotBase`（副作用，同時是畫布頭端）、`PropertySlotBase`（寫入目標，不求值）。**這些基底刻意是零序列化欄位**，使用端才能加泛型子類而不改變序列化格式。
- Slot 的族（family）身分是具體 Slot 型別，不是結果型別。同為 `string` 的兩個原生 Slot 型別是兩個族。Token 的對外族由 Token.OutputSlot／FamilyType 宣告，不由內部輸入 Slot 推測。
- 公式接收：同族 `BodyBaseType` 優先。Slot 覆寫 `AllowCompatibleResult` 可額外接受結果型別可指派、Pack 相同的其他族，並以 `ExcludedFormulaFamilies` 排除；`CandidateBodyBaseType` 只描述候選搜尋範圍，最後一律以 `AcceptsBody` 判定。拉線、驗證、求值用同一套接受條件。
- `AcceptsCompatibleBody` 與 `AcceptsCompatibleSlot` 將來源資訊交給同一個 `AcceptsSource`：同族優先，跨族才檢查開關、Pack、Result 與排除名單。Body 以實際公式型別判族／排除；Token／Property 以宣告 Slot 的 `FamilyType`／`BodyBaseType` 判定，不追入 Token 子樹、不依目前值猜型別。使用端先確認自己的求值能力，再委派相容政策；AP 的三種讀取來源共用此政策，LogicGraph 的 Token／Property 仍採同族契約。寫入端與資產接收另依原契約。
- Formula／Token 換來源候選共用 `ReplacementFormulaSlot`，依來源自身族取 Property／Token 的宣告 Slot，或同族父欄位實例，再回退型別建立。Token 選單與 picker 都問 `AcceptsToken`；拿不到實例才沿用族／結果型別的近似判斷。多個接收端不改變已定型來源的候選，替換後逐條用 `Accepts*` 保留或斷開連線。

### 多族輸入

- `UnionSlotBase : FormulaSlotBase` 保存來源分支 `selectedSlot` 與其 Node；Union 預設值由執行層以 TResult 獨立保存，DefaultEditType 為 ResultType，不委派給分支。2～5 分支由使用端 factory 提供；非序列化候選只供相容判定。GraphKit 不求值或轉換結果。
- 接收共用四種 `Accepts*`：優先唯一原生族配對，其次唯一相容分支；仍有歧義則拒接，不按宣告順序猜測。分支不得重複或巢狀，必須相同 Pack。
- 一個欄位一個 Port，chip 顯示可接來源族以 ` | ` 分隔；主列只顯示 TResult 常數框，不提供常數選族。接線依來源自動選族，斷線不改 Union 預設值。
- Union 不列入 FormulaKinds 或族名稱索引；來源節點的結果／chip、轉存 Token／Asset 與資產下鑽使用實際選中族，不能把 Union 的 TResult 當成來源結果。
- 來源原地換型後，所有仍相容的 Union 接收端必須以 SetNode 重新選族，包含視窗與非視窗交易。ConfigurationError 為只讀診斷，getter 不自動修復序列化內容。
- 執行層繼承此載體並實作求值；LogicGraph 提供非同步泛型 Union，AP 原有同步 Slot 不受影響。既有四種零欄位 Slot 基底維持零欄位。

### 3.3 Token 與 Property

- `GraphToken`：具名的公式端點，有自己的畫布、取值欄位與候選池。唯一性是「族＋名稱」。Token 節點存 `GraphToken` 物件參照，改名不斷線、刪除立刻變 null 由驗證報錯。**不要改回字串 key**。
- GraphToken 是共同載體，也可供通用工具直接使用。具體 Token 子類宣告對外 OutputSlot、FamilyType、ResultType、PackType，Slot 保存真正求值的輸入；ConfigurationError 純讀檢查序列化輸入。輸入可為 Union，對外仍是原生族。Slot 不負責建立或替換 Token。
- 新增 Token 選單讀取目前 Pack 的 FormulaSlotBase.TokenType 配對，排除測試組件。存在明確宣告時只列配對的 Token；沒有宣告的通用工具維持原生 Slot 的 GraphToken 建立方式。轉存依對外族找唯一宣告，重名族拒絕猜測。抬升資產參數保留具體 Token 類別。
- FormulaFamily 只索引 IFormulaFamilyDeclaration 的 Slot 宣告；Token 反查鍵為具體 Token 型別＋Pack，重複宣告記為歧義，不能採掃描順序取第一個。第一次反查探索已載入且引用 GraphKit 的組件，後續使用型別快取；Slot 建構也可登記同一份配對。只反射配對探索與 OutputSlot 建立，不以反射執行求值。僅由序列化／探索使用的具體 Slot 應保留無參數建構子（Unity Preserve），新組件／腳本更新由 Domain Reload 重建索引。
- 開圖／重載工作副本時，HGTokenCleanup 依 Token.IsObsolete 自動清除過時端點並斷線，來源與原候選保留到目前圖候選池，過時代理從候選池移除。來源／子樹保持共享引用及座標，只有指向過時 Token 的引用斷開；具名常數隨端點移除。
- 清理只作用於隔離副本，成功後標記內容未儲存、撤銷驗證並輸出清除數與斷線數；存檔才寫回。Owner、非視窗 session、獨立資產均使用同一清理器，清理後才建立歷程基準，取消重讀仍會清理。引用資產不遞迴改寫，須各自開啟。
- 通用 GraphToken 的輸入若已有不同的 TokenType 宣告，或直接以 Union 冒充族，即為過時。使用端具體 Token 可依宣告消失／輸入型別失效判定過時；族配對歧義是配置錯誤，不因此刪除具體 Token。未宣告 TokenType 的通用工具仍可使用 GraphToken。
- Token 庫與 HEAD Header 顯示對外族，來源列顯示輸入接受族；代理換來源用 OutputSlot。AssetGraphSchema.Slot 是對外宣告，實際求值須使用 schema.Token.Slot，不能拿宣告欄位當內容。Token 內容轉存資產時依 Union 的選中來源族建立資產，保留外層轉換設定。

### 公式資產根輸入

- AssetGraphSchema.ReadCached 僅用於求值；編輯器檢視使用 Read。InvalidateCache() 清除全部，InvalidateCache(asset) 僅移除指定資產且保留其他項目。建立短命資產的消費端須在銷毀前移除其快取，避免 static dictionary 保留已銷毀物件及定義。

- IFormulaGraphAsset 提供 Input／SetInput／ConfigurationError；公式資產的 Root 為 Input.Node。Input 可以是 Union，根來源可為相容的公式、資產、Token 或 Property，也可不接線使用常數。
- 進入資產畫布時深複製 Input、Orphans、Tokens、Properties，存檔以 SetInput 寫回整個輸入。HGAssetSnapshot.Input 保存完整 Slot，Undo／Redo／失敗回復也整體替換它，保留 Default、Union 分支及 HGSlotSetting。
- 一般 ActionAsset 仍用合成 ActionSlot 承載根，儲存走 SetRoot，不能把根換成 Token／Property。兩類資產的庫資料均與根輸入在同一次 DeepCopy 內，維持引用一致。
- Core／Editor 驗證公式資產的 Input，不拿呼叫端的對外 Slot 當成內部接收端；資產參數的循環探索走 Token.Slot，不走對外宣告欄位。
- `GraphProperty`：圖內具名、型別化儲存定義，唯一歸屬為 `IPropertyOwner.Properties`。所有節點以單一引用指向庫；驗證拒絕未登記定義。初始內容可明確為 null。讀取不求值寫入者，寫入邊不構成求值循環。**定義只說「值存在哪」，值本身不在定義上**：`Store`（`GraphStore` 值庫資產）＋`Key`（空＝沿用名稱）。
- `GraphStore`（`Runtime/Graph/GraphStore.cs`，選單 `HaruFamily/Graph Store`）：值庫資產。值以（族 Type, Key）為鍵，執行中寫入的值**只留在記憶體、不寫進資產檔**；Domain Reload 與進 Play 都回到未寫入。規則：
  - 同一個值庫、同族、同 Key 就是同一格，不論是哪張圖、哪個圖複本、資產的哪個呼叫位置。換一個值庫就是另一組值；同值庫換 Key 就是另一格。
  - 未寫入時讀取回初始內容的深層複製（落地在值庫，之後讀到同一份），所以原地修改不會改到定義。多個定義共用一格而初始內容不同時，以第一個讀到的為準，要避免。
  - 沒指定值庫的定義沒有儲存位置：`CurrentValue` 回初始內容、`SetValue` 回 false；三個驗證器都報錯（`graphkit.property.store-missing` 等）。
  - 圖外程式直接對值庫 `Write<TSlot>(key, value)`／`TryRead<TSlot>(key, out value)`；`Capture()`／`Restore(snapshot)` 記下與還原整個值庫（深層複製、可重複還原、只認本值庫的快照），供試算復原與失敗回復；`Remove`／`Clear` 清除。
  - 已移除：`RetainValue`／`_executionLocal`（保留開關）、每圖實例各一份的執行期儲存。需要「每個實例各一份」時給每個實例不同的值庫或不同的 Key。
  - **預放值**（`GraphStorePreset`，序列化在值庫資產的 `_presets`）：手動先放好的內容，Key＋借用該族 Slot 的 `_default` 存值，族身分＝Slot 型別。那一格未寫入時，讀取回預放值的深層複製，**優先於 Property 定義上的初始內容**；圖改不到資產上的預放值。`TryRead` 對有預放值的格子回 true；`IsWritten`／`HasValue` 仍只看執行期寫入。同（族, Key）重複時取第一個。預放值被編輯（`OnValidate`、`AddPreset`／`RemovePreset`）時丟掉已落地但未寫入的副本。
  - 值庫 Inspector 是 `Editor/VisualEditor/Panels/GraphStoreEditor.cs`：上半編輯預放值（「＋ 新增一格」列出專案所有公開、非 Union、非測試組件的 Slot 族；值用 Unity 內建 `PropertyField` 畫 Slot 的 `_default`，Undo 與存檔是內建行為；清單值改用 `ReorderableList` 畫（每一項前面只放序號，不用內建的「Element N」），標題列可以收合（預設展開；型別群組與清單的收合狀態存在 `SessionState`，選取改變重建 Inspector 也記得，不存檔；拖曳中不經過 `Foldout`，避免它自動展開並吃掉拖放），可拖曳排序，把資產從 Project 視窗拖到清單上（收起時拖到標題列）會加到尾端（只收資產檔裡、型別相符的物件；拖 Prefab 進元件清單取根上的元件）；Slot 沒有 `_default` 欄位時退回 `HGValueField`），下半唯讀列出執行中寫入的值並可清除。
- 側邊庫直接呈現圖層定義。標題列顯示值庫名稱（未指定顯示「未指定值庫」）；展開後第一列選值庫資產、第二列填 Key（留空＝沿用名稱），其下才是初始內容。新定義沿用同一個庫裡最後一個已指定的值庫。MCP `configure_property` 以 `store_path`／`store_key` 設定（空字串＝清除／沿用名稱）。
- 寫入目標由 `PropertySlot.Node` 保存，介面只用目標選單；PropertyNode 無接收端。舊輸入欄位與型別已移除，既有資產已由 Unity 重存。
- `PropertySlotBase` 欄位的型別 chip 依 `FamilyType` 顯示對應 FormulaSlot 族的 `[HGKind]` 名稱；未指定名稱時沿用結果型別短名。

### 3.4 文件與能力

- 可編輯的圖實作 `IGraphDocument`：roots、驗證旗標、`InvalidateValidation`／`Verify`／`DeepCopy`、`PackType`、`ItemSlotType`、root 識別值與用詞（`RootChip`、`RootNoun`、`WindowTitle`），以及 `HGCapabilities`。
- `InvalidateValidation()`（legacy Owner 為 `IGraphOwner.InvalidateGraphValidation()`）只撤銷文件的已驗證旗標，與編輯器的未存狀態無關。未存與 Undo 由 `HGModel.MarkContentChanged()`／`MarkLayoutChanged()` 管理（`HGModel.Dirty`）；**不要用 Dirty 字眼替驗證狀態命名**。
- `HGCapabilities`（`SharedAssets`、`Tokens`、`Properties`）由文件宣告。沒宣告的能力，編輯器整組收掉對應的庫、選單與右鍵。**不要讓編輯器從「清單有沒有資料」推測能力**。
- 生效能力是 `HGEditorExtensionContext.CapabilitiesOf`：context 有 `HGEditorProfile` 時**整個取 Profile 的能力，文件宣告被忽略**，不做聯集。使用端替文件新增能力時，要同時更新它正式入口 Profile 的能力，否則庫與選單不會出現。
- root 識別值型別是 `object`，比較、建立、跳轉與穩定 Id 使用原值。**不要把它轉回 `Enum`**，那會把時機概念綁回 LogicGraph。
- 文件可選實作 `IGraphRootKeyDisplay.TitleOfKey(object)`，提供尚未建立 root 的顯示名稱。`HGModel.RootKeyTitle` 供下拉、建立選單與已存在提示共用；未實作或回空白時退回 key.ToString()。節點 Header 仍取文件的 TitleOf(root)。顯示查詢不可建立 root、寫資料或變更排序；名稱相同不代表識別值相同。
- 可選 `IGraphExecutionDocument` 提供執行觀察 source 與內容版本。

## 4. 硬規則

違反任何一條都視為錯誤修改。

1. **序列化身分是資料契約。** `[SerializeReference]` 在資產裡記錄 `{class, ns, asm}`。改類別名、namespace 或 asmdef name 等於改資料格式。要改之前，先掃使用端資產裡實際存在的記錄，再決定用 `[MovedFrom]` 接回或改寫資產，並取得擁有者同意。
2. **反向旗標不可改名。** `_disabled` 不可改成 `_enabled`：舊資產沒有這個欄位，反序列化成 false 會把全部內容關掉。
3. **零欄位基底保持零欄位。** `GraphSlotBase`、`FormulaSlotBase`、`ActionSlotBase`、`PropertySlotBase`、形狀基底只能加抽象或虛擬成員，不能加序列化欄位。
4. **編輯器只改工作副本。** 開圖時 DeepCopy 出 `HGModel.Data`，所有編輯都在副本上，存檔成功才寫回 Owner；取消就重抓 Owner。不可在編輯流程直接改 Owner 上的文件。唯一例外是已確認遺失的 SerializeReference 資料清理（§6.3）。
5. **保存與驗證分離。** 視窗存檔、`HGModel.Save`、非視窗 `Commit` 與獨立資產焦點都允許未完成內容，不呼叫診斷／Verify 作存檔閘門。內容修改撤銷已驗證旗標；Owner 純版面且原本已驗證時可沿用旗標。視窗剛明確驗證且內容未再變更時，保存該次旗標。工作副本、遺失型別清理、版本衝突、複製與寫入失敗仍走既有交易。驗證規則不因可保存而放寬，使用端負責執行前檢查。
6. **載體存取走型別契約**（`FormulaSlotBase`、`ActionSlotBase`、`IGraphHead`、`IOrphanPool`、`ITokenOwner`、`IPropertyOwner`、`IGraphAsset`），不要用成員名反射。`MethodBase.Invoke` 不會補預設參數，簽章一變就在執行期壞掉。
7. **斷線不等於刪節點。** 節點只靠 SerializeReference 的引用路徑存活；斷線時要把失去引用的載體放回候選池（先保留可見座標），否則重建時整棵子樹會消失，存檔後資料就真的沒了。
   - 畫布刪除載體也要先拆開其直接來源，再把沒有其他引用的來源放回目前焦點候選池；來源的子樹與座標保留。多選刪除只移除選中的載體，不沿來源接線遞迴刪除。
   - 視窗移除 root／Timing 或清單項目，只移除接收端容器與該項引用；沒有其他引用的直接來源及被移除頭端的候選節點轉存目前焦點候選池。先固定可見座標，來源的 Id、備註、內部連線與整棵子樹保持不變，最後一個 root 移除後仍可顯示候選節點。
   - 清單的 ✕ 與右鍵移除共用 RemoveListItem；Timing 移除走 RemoveTimingGroup。兩者以 CaptureRemovedItemSources 在結構移除前擷取來源、移除後 PreserveRemovedItemSources 檢查其他使用者。走訪在 GraphNode／Slot 來源邊界停止，不能遞迴斷開來源自己的子欄位；共享 Slot 本身也不清空，以免切斷其他保留中的使用者。此規則同樣涵蓋清單元素內嵌的分支物件。
8. **複製節點只重設載體 Id**（`HGModel.ResetNodeIds`），`shared` 包含所有引用的庫 Property 與目前作用域 Token。複製庫定義才換定義 Id；整圖複製時根與庫必須在同一次複製中保持引用一致。
9. **圖走訪的 visited 一律用 `ReferenceComparer.Instance`**（Editor 端 `HGRefComparer`）。裸 `HashSet<object>` 對 struct 走值相等，會無聲跳過子樹。
10. **Core 驗證與視覺驗證要同步改。** 文件 `Verify()` 與手動 `HGValidator` 使用相同規則；視覺驗證補上可跳轉位置，診斷不阻擋保存。
11. **診斷是純資料。** `GraphDiagnostic` 只存穩定 `Code` 和字串位置（document／focus／node／token／field path），不可持有 `HGRow`、`FieldInfo` 或視窗物件。Code 用穩定機器識別，不用本地化文字或方法名。
12. **面板不認識 model 與焦點。** 面板只收一次性快照與命令委派，不可反過來呼叫視窗；版面由視窗管理，面板自己的視圖狀態（高度、捲動）自己存。
13. **視窗偏好不進文件。** 庫的停駐、排序、顯示、欄寬等偏好存在 EditorPrefs（`HaruGraph.*` 鍵），不標 Dirty、不進 Undo。節點圖本身的收合版面（欄位 ⊖／⊕、清單折疊、註解框收合、節點內摺疊群組）與節點群組（§5.4）是例外：它和座標一樣是作者安排的版面，存在實作 `IGraphViewStateOwner` 的文件或資產上（`GraphViewState`），切換標未存檔、進 Undo，但以 `MarkLayoutChanged()` 記成版面修改，存檔沿用上次驗證。
14. **`[HG*]` 屬性的命名權留在 GraphKit**，所有使用端共用同一套，不可下放給使用端自訂。

## 5. 編輯器結構

`HaruGraphWindow` 是依責任拆分的 partial class，**所有欄位只宣告在 `HaruGraphWindow.cs`**，其餘分部檔只放方法：

| 檔案 | 責任 |
|---|---|
| `HaruGraphWindow.cs` | 欄位與常數、`OnGUI`、版面與分隔、`EnsureGraph`、`Invalidate`、`LiveVerify`、快捷鍵、工具列 |
| `.Session.cs` | 開窗入口與選單、`Bind`、存檔／取消／驗證交易、資產焦點進出 |
| `.Panels.cs` | 左右庫區分派、庫的停駐與顯示、Token／Property／資產庫命令、`ConsoleView()` |
| `.Canvas.cs` | 畫布、zoom、格線、連線、節點與 Header 繪製 |
| `.Rows.cs` | 參數列與清單列的繪製與互動 |
| `.Input.cs` | 畫布輸入、框選、複製貼上、刪除、排版與定位 |
| `.Link.cs` | 拉線相容性快取、命中測試、接線與斷線 |
| `.Source.cs` | 換來源、Token／資產／Property 節點建立與拖放、轉存、右鍵選單 |
| `.Execution.cs` | 執行觀察、session 選擇、Hold |
| `.NodeGroups.cs` | 畫布節點群組：建立、繪製、整組移位、分頁、註解、改色、選取、右鍵選單、拖放進出的成員判定 |
| `.FlowStructure.cs` | 流程步驟的結構命令：跨清單搬移（`TransferFlowSteps`）與包進外層容器（`WrapFlowSteps`），守衛共用 `HGFlowStructure`，沿用視窗交易與歷程 |
| `.Nested.cs` | 內放 Node：槽位與清單插入位置的命中、拖入／拖出與組合／連線模式切換、Slot 框與拖曳預覽繪製、Node Header 收合 |
| `.FlowEditing.cs` | 流程基本編輯、generation／歸屬／唯讀檢查、來源選單與暫存值編輯；沿用視窗交易與歷程 |

資料流：Owner → 明確 binding 或 legacy 欄位探索 → DeepCopy 成 `HGModel.Data` → `HGFocus` 決定中間畫布在編輯哪些 root → `HGGraph.Build` 每次資料變動整份重建節點與列 → 視窗用 IMGUI 繪製 → 存檔時清理遺失型別、DeepCopy、撤銷過期驗證、通過版本守衛後寫回。

工具列「驗證」與公開 `Validate()` 明確執行診斷。內容修改、Undo／Redo 保留舊報告並標示「待重新驗證」；過期報告只供參考，須重新驗證才能跳轉。純版面修改與一般保存不清除報告；載入／取消或開啟另一份資產交易才清除。保存前若需清理遺失資料，報告也標過期。共用資產內容保存後撤銷引用者驗證並將目前 Owner 報告標過期，不自動重驗或洗 Console。

Owner 手動驗證先收結構／Tool／畫布診斷，無錯誤才經 `HGOwnerValidation.VerifyDocument` 驗證工作副本；未通過或例外必須回報錯誤。沒有未存修改時，經 Model 的同一版本守衛保存驗證旗標，供 Inspector 讀取；有未存修改時只記 `pendingValidationSave`，由下一次保存寫回。保存可沿用這次仍新鮮的結果；其餘內容保存撤銷工作副本及儲存副本的驗證。純版面保存只有在工作副本與目前已儲存文件都已驗證時才保留舊旗標。非視窗 Commit 仍撤銷旗標。

Console 只有一個驗證結果，另以中性文字顯示「有未儲存變更」。沒有本次報告且圖無未存修改時，可顯示目前 binding 的已儲存驗證結果；不彙總 Owner 的其他文件。

**存檔範圍**：`HGModel.Save` 只寫 Owner 所在的資產檔（`AssetDatabase.SaveAssetIfDirty`），資產焦點的存檔只寫該資產；都不呼叫全域 `SaveAssets`，不會順手寫出專案裡其他 dirty 資產。Owner 是場景物件時只標場景 dirty；是 Prefab 實例上的元件時另外呼叫 `PrefabUtility.RecordPrefabInstancePropertyModifications`。Owner 已被刪除時，關閉視窗的存檔與捨棄都直接放掉工作副本。

**選取切換**：選到另一個可編輯對象時，有未存修改只記 `pendingTarget` 在工具列提示。選到無關的東西（或取消選取）時，有未存修改就不動作、不跳對話框；沒有未存修改才回閒置版型。

**存檔快捷鍵**：Ctrl+S 立即保存目前 Owner／獨立資產；第一次成功保存後 0.8 秒內，再放開並按下 S（Ctrl 可持續按住），先驗證再保存。長按 S 的重複 KeyDown 不執行；其他按鍵（Ctrl 除外）、滑鼠按下、失焦或清除報告中斷連按。驗證失敗仍可存檔，保留錯誤報告與未驗證旗標。工具列存檔提示提供這兩種操作。

**節點搜尋（Ctrl+F）**：畫布上按 Ctrl+F，或按工具列的「搜尋」鈕，開畫布內搜尋列 `HGNodeSearchBar`（`Panels/`，畫布右上角），搜目前焦點 `graph.Nodes` 的全部節點，包括被收起的，不跨焦點。比對節點名稱（Token／資產／Property 補引用對象，`NodeSearchName`）、chip、註解，以及所屬群組的註解與所在分頁名稱；空白分詞，每詞都要命中同一顆節點，不分大小寫，所以群組名可以和節點名組合著篩。群組的修改不重建圖，`MarkViewStateChanged` 會作廢命中快取。輸入時只高亮：命中的節點加淡選取色外框，沒命中的壓暗；沒有命中時不壓暗。Enter／↓／F3 跳下一筆，Shift+Enter／↑／Shift+F3 跳上一筆，頭尾循環；跳轉走 `FocusDocumentNode`：被收起的先 `RevealNode`（展開欄位、清單、群組與分頁，寫回 `GraphViewState`，記成版面修改），再選取並置中。因為會寫版面，輸入時不自動跳。Esc／✕ 關閉，視角停在目前這一筆。搜尋列在 TextField 之前自己判 Enter／Esc／方向鍵；點回畫布時放掉輸入框焦點，畫布快捷鍵才收得到。游標壓在搜尋列上時，底下的節點、Header 工具列與群組標題都要遮掉指標事件（IMGUI 讓先畫的先拿事件）。

### 5.1 IMGUI 陷阱

- Node Header 與來源替換選單的 Action／Formula 顯示 Label，完整 class 名稱與功能說明放 Tooltip。來源選單使用 `HGSourceDropdown`（PopupWindowContent），Group 以資料夾導覽；搜尋獨立比對 Label、Group、結果型別與原始 class 名稱，空白分詞且每詞皆須符合，不受目前資料夾限制。同名候選補結果型別，搜尋時另補分類路徑；項目仍以自身 Apply 身分選取，不以名稱反查。上下鍵選取、Enter 確認、Esc 關閉；點路徑返回上一層。畫布 Ctrl+F 同樣支援 inline class 名稱。來源候選依 Group、Priority、Label、完整型別名稱排序。

- 開啟 Token／Asset 畫布時，以 100% 縮放將 HEAD 起點放在畫布左上方 20px 內距。定位在建圖完成、套用節點疊放順序之前執行，不用全圖 bounds，避免大圖被縮成總覽。從畫布節點進入時，視窗按焦點 Id 記住來源焦點與 pan／zoom，退出時還原；庫與其他入口只定位起點，不建立返回視角。這些記錄不進資料、Dirty 或 Undo；換文件／重載及 Owner 歷程換副本時清除。Asset 的 Token 返回依目前工作副本重解 Token Id；跨資產返回重新開啟資產交易，不復活已捨棄的內容。
- 縮放共用 `MinZoom = 0.000001`／`MaxZoom = 1.8`（比例值，下限只防除零與極端座標），滾輪每 3 單位 delta 乘／除 1.1，保留滑鼠錨點。`A`／聚焦全部、`Space`／聚焦選取與群組使用 `CalculateFrameZoom` 依 bounds 容納目標，上限 1.4；`FrameNodes` 只以未 Hidden 節點初始化與擴張 bounds，聚焦選取時再依 `selectedIds` 篩選。多選框住整組，無符合節點時不移動視角；聚焦不改選取、資料或 Dirty。
- 低於 30% 進入簡化總覽：節點輪廓、Header 色帶、選取／搜尋外框與連線保留，標題只在投影寬至少 70px 時畫；不建立節點欄位控制項或接點命中，也不允許點線剪斷。單擊選取後左上說明仍以正常大小顯示，雙擊節點回到 100% 並置中後編輯。中鍵平移、滾輪、框選與 F 沿用。總覽切換與 viewport 集合同在 Layout 進行；hotControl、拉線、放置、節點／群組拖曳期間延後切換，避免途中更換控制項。
- 畫布節點以 graph-space viewport（含 Port 邊距）剔除。控制項集合只在 Layout 更新，輸入與 Repaint 沿用同一集合；`hotControl` 持有期間凍結集合，拖曳釋放後才刷新。文字編輯中且視角未動、全圖節點 Id 集合未變時才凍結集合，避免打字改變節點高度而丟失 caret；新增／刪除節點須在下一次可更新的 Layout 刷新。全圖 Id 快照與可見 Id 清單分開保存，不以每次內容重建的 generation 判斷結構變更。控制項集合更換時結束鍵盤／文字焦點，避免控制項序號改指其他欄位；單純內容重建保留集合，換焦點／文件才清空。剔除不設定 `Hidden`，不影響接線、框選、搜尋、驗證與執行。取消選取的空註解框即使在畫面外也要收起。
- `RefreshRowGeometry` 只重算座標／寬度改變的節點；建圖、Port 重建時清幾何快取。節點 Id、欄位路徑及列 owner 查詢按 `HGGraphView` 建索引，不能在每條線上重新掃整張圖。`AutoLayout` 用列 owner 索引建立父子關係，保留第一次引用的樹形排版及作者已存座標。
- 格線與連線只在 Repaint 繪製。`EnsureLinkVisuals` 比對全部 Port 的位置、方向、可見性（包括 Tool provider），改變或重建才重算 Tab 殘影／折疊扇形並作廢折線快取。一般層、高亮層與 `LinkAt` 共用同一份路徑；平移／縮放只改投影。完整折線 bounds 在逐段裁切前排除畫面外路徑，裁切段重用陣列。快取不跨 Port generation。
- Editor Profiler 標記 `GraphKit.BuildGraph` 涵蓋 dirty 建圖處理，`GraphKit.DrawCanvas` 涵蓋畫布單次 GUI 事件；量測須區分初次開啟、局部平移／縮放、全圖可見及編輯重建，不能把載體減量比例當成耗時改善比例。
- 節點內容控制項（Tab、Foldout、enum／bool 按鈕、數值與文字輸入等）吃掉左鍵 MouseDown 後，由 `DrawCanvas` 統一同步節點選取：不在選取集合的節點改為單選，已選節點保留多選，清掉畫布群組選取；不移動視角、不碰鍵盤／hotControl、不另加 Dirty。控制項上的 Ctrl／Shift 不切換節點選取。未被控制項消耗的點擊仍交 `HandleCanvasInput`；標題、Port、拉線／放置模式、被浮層遮蔽及既有 hotControl 的事件不走此同步。
- 變數庫各 Property 獨立展開，不限制同時展開數量；拖入資產只展開目標項。展開狀態由面板按 Id 保存，Reset 時清除，不進 Dirty／Undo。多個清單展開時，項目重排只收集正在拖曳之 Property 的目標位置。
- Token 庫與變數庫的格子是同一組操作：雙擊改名、拖到「＋」上放開＝複製、拖到「－」上放開＝移除，右鍵選單（改名／複製／移除）是同一組的可見入口。複製 Property（`HGModel.DuplicateProperty`）是建立新的儲存位置：定義與初始內容深拷貝（資產只抄參考）、換新 Id、名字「原名 複本」，圖上沒有節點指向它；拖到畫布才是引用。右鍵改名走 `HGInlineRename.Begin`：選單回呼在 OnGUI 之外執行，只記狀態不碰鍵盤焦點，焦點由下一次 `Draw` 搶。
- 座標：graph → clip 是 `(graphPos + pan) × zoom`；自訂命中測試（節點、連線、框選）一律在 graph space 計算。
- **先畫節點、再處理畫布互動**，控制項才會先吃掉事件。畫布平移前仍要確認 `GUIUtility.hotControl == 0`。
- **畫布快捷鍵要讓給文字輸入**：左右庫與焦點列畫在畫布之後，游標停在畫布上時按鍵會先到 `HandleCanvasInput`。它的 `KeyDown` 分支在 `inlineName.IsEditing` 或 `EditorGUIUtility.editingTextField` 時一律不處理（A、Space、Delete、Ctrl 系列都不攔），只有 F3（搜尋跳下一筆）排在這個判斷之前。新增畫布快捷鍵要放在判斷之後；改名框只看 `IsEditing`，因為它重新搶焦點的那一幀並未握著焦點。
- **節點重疊時輸入跟著畫面走**：`graph.Nodes` 的順序就是繪製順序（越後越上層）。IMGUI 依繪製順序分發事件，所以 `DrawCanvas` 在 `hotControl == 0` 的 MouseDown／DragUpdated／DragPerform 先用 `NodeAt` 找出最上層節點，其餘節點畫的時候把事件設成 `Ignore`，畫完還原成遮罩前的型別（不可還原成原始型別，會把已 `Use()` 的按鍵復活）。接點命中（`InputPortAt`／`OutputPortAt`）同樣只認最上層節點。
- 連線：一般線在節點之前畫（壓在節點下），選取中節點的線在 `EndZoomedCanvas` 之後畫（浮在最上層）。形狀固定為「水平短線 → 圓角 → 斜直線 → 圓角 → 水平短線」（`BuildLinkPath`），方向依接點位在節點左半或右半決定，不依輸入／輸出。點線剪斷（`LinkAt`）用同一份路徑，點在節點上時只剪得到浮在上層的線。清單／Foldout 折疊時，元素的線仍從標題列的代表接點畫出（接點本身不可起手或放線）；不同目標依高度扇形等角散開（`RebuildFoldFan`），這是頭端不水平的唯一例外。
- 收合線以「可見的折疊祖先列＋另一端的實際 `HGPortKey`」合併，同一關係只畫一條，實線優先於殘影；不同容器、不同 Port 不合併。`RebuildFoldFan` 先掃完整圖挑代表線，再依去重後的目標數分配角度；一般層、選取層與 `LinkAt` 都跳過 `foldedDuplicateLinks`。Group 隱藏端的重複殘影也合併，維持原有朝向、不加入扇形。只有一個目標時角度為 0。合併不改 `HGLink`／Slot 資料；點擊 `foldedMergedLinks` 的多引用代表線只提示先展開，單引用線與展開後的各欄位照常剪斷。
- 清單標題只註冊純顯示的 Aggregate（`HitRect = Rect.zero`），不註冊新增元素的 Input／Output。新增用清單底部的新增按鈕，再從元素的普通 Port 接線；標題箭頭只折疊清單內容。清單沒有整批子樹切換、solo 或對應右鍵選單；`ApplyVisibility` 只套用實際 Slot 的隱藏記錄，清單層級的隱藏 key 保留在資料但不影響顯示。
- List／Foldout 收合且有線時，右邊界顯示高 10px、寬 `LinkThickness` 的短豎線（`DrawAggregatePort`）；向外短線由實線／殘影本身構成，不重疊補畫。彙整出口沒有圓圈、中心點、＋／－、hover／相容高亮或吸附；展開、空清單或隱藏的容器不畫。`AggregatePortPosition` 把欄位圓心移至右邊界；實線與殘影的 `fromAggregate` 從豎線中央起畫，不再裁掉接點半徑。`LinkAt` 排除彙整出口本身，離開出口後的連線仍沿既有規則剪線。一般 Port 保留原外觀與個別 Slot 子樹操作。
- 收合欄位的線畫成殘影（實線短線＋圓角，進斜線後轉漸淡虛線；淡出長度固定，兩端太近才依斜線長度比例縮短）。欄位端一定畫，目標節點仍顯示時目標端也畫；殘影不參與命中。欄位在折疊清單裡時，欄位端從清單的代表接點起畫，和看得到的元素線同一把扇（`RebuildFoldFan` 也收殘影）。
- 接點：外環永遠畫，中心實心點表示有接線（○／◎）；顏色只表達用途與錯誤，不表達接不接。
- MouseDown 落在某節點上就把它提到最上層（`RaiseNode`），順序記在視窗的 `raisedNodeIds`，每次重建圖後由 `ApplyNodeOrder` 套回；純視圖狀態，不進文件與 Undo。順序改變時要清 `GUIUtility.keyboardControl`：控制項 id 依繪製順序發，不清的話輸入中的框會對到別顆節點的欄位。
- 平移只用中鍵；Alt 是 Slot 顯示開關的 solo 手勢。
- `GenericMenu`／`AdvancedDropdown` 的回呼在 OnGUI 之外執行，`Event.current` 是 null；需要滑鼠位置時在建立選單時先捕捉。
- hover 才顯示的控制項：`GUI.Button` 本身每次都要建立，只換內容，否則 control id 會錯位。
- 拉線相容性在起手時對整張圖算一次並快取；拖曳中若改圖，必須重新計算。

### 資產庫資料夾選擇

- `HGAssetStore.TryPickFolder` 從目前有效的庫位置開啟原生選擇器，未設定時從專案 Assets 開始。允許 Assets 本身及其子目錄，以完整路徑及目錄分隔邊界判定，不接受同前綴的兄弟目錄。
- 磁碟資料夾存在但 `AssetDatabase.IsValidFolder` 尚未識別時，執行一次同步 Refresh 再驗證，支援在選擇器中新建資料夾及父目錄。已匯入的資料夾不刷新；Folder getter 不匯入、不建立資料夾。
- 成功才保存 EditorPrefs 並刷新資產庫索引，視窗通知完整相對路徑；取消不提示、不變更設定。失敗寫 Console，並透過可選 `onError` 回呼供視窗通知，保留原設定。

### 5.2 主題與配色

- 顏色的唯一來源是 `HGTheme` 的欄位（初始值＝預設主題）；`HGStyles` 以同名屬性轉讀。繪製碼不寫 `new Color(...)` 常數，只能從主題色衍生。套件只內建預設主題；新增顏色鍵時，初始值就是預設主題的值，使用者的主題檔缺這個鍵時會沿用它。錯誤紅與警告琥珀留在 `HGStyles`，不進主題。
- 主題檔 `*.graphtheme.json` 放在專案或套件內任何位置，只寫要改的鍵，顏色可寫 `"#RRGGBB(AA)"`。選擇存 EditorPrefs `HaruGraph.Theme`（主題檔 GUID），入口是視窗分頁的 ⋮ 選單；讀不到時 Log 並退回預設。
- 節點圖不跟 Unity Light／Dark 主題：視窗與確認框的 `OnGUI` 包在 `HGSkin.Scope()`，只在 Repaint 暫時改寫 EditorStyles／`GUI.skin` 的字色與底圖並在 finally 還原；`HGStyles` 的 GUIStyle 一律用 `Ink` 設滿所有狀態字色。新增繪製入口要同樣包 Scope。主題勾選框樣式沒有可拉伸的中段，Toggle 的 rect 一律走 `HGSkin.ToggleRect`（14px 見方），直接傳整條欄位會把貼圖邊緣拉成一條尾巴。ObjectField 選取鈕、Color／Curve／Gradient 欄位與選單仍由 Unity 繪製。
- 新增會快取顏色的貼圖或樣式，要掛進 `HGStyles.ResetCache()` 或 `HGSkin.ResetCache()`，換主題時才會重建。

### 5.3 Undo

- Ctrl+Z／Ctrl+Y 由 `HandleGlobalKeys` 在所有控制項之前處理，文字輸入中也一樣。`AfterHistorySwap` 與 `ApplyAssetState` 一律先 `EndTextEditing()`（取消改名框、放掉鍵盤焦點）：輸入中的框握著自己的字串緩衝，不放掉就會把復原前的字寫回資料。改名框編輯中的 Ctrl+Z／Y 只吞掉按鍵，不動歷程。
- Owner 歷程換副本後，Token 畫布以 Token Id 重指到新副本；那顆 Token 在這一步消失才退回 root 畫布。不可留下 `HGFocusKind.None`，那是一張空白畫布。
- 快照式，掛在 `HGModel.MarkContentChanged()`／`MarkLayoutChanged()`：0.4 秒內連續修改合併成一步，上限 40 步。Undo／Redo 會整份換掉 `Data`，之後要依穩定識別重新解析焦點。
- 資產焦點不在 Owner 工作副本裡，有自己的 `HGAssetHistory`（同樣 0.4 秒、40 步）。視窗層一律走 `DoUndo`／`DoRedo`／`BreakUndoMerge` 路由。
- 資產的根內容、候選池、Token 清單、Property 定義必須在**同一次** `GraphDeepCopy.Copy` 裡複製，否則 Token／Property 節點會指到不在清單裡的孤兒定義。

### 5.4 節點群組

使用者介面叫「群組」，程式一律用 NodeGroup 前綴，和 root 群組、`HGRowKind.Group` 分開。實作在 `HaruGraphWindow.NodeGroups.cs`。

**資料與框**

- 群組是版面，不是節點：`GraphViewState._groups` 裡的 `GraphNodeGroup` 記 `Scope`（焦點 Id，同一份文件的不同畫布各自有群組）、註解（`Title`，見「標題列與註解」）、`Rect`、顏色（主題調色盤索引 `ColorIndex`，或自訂色 `UseCustomColor`／`CustomColor`）、`Collapsed` 與成員節點 Id。不影響執行、驗證與節點資料；所有修改走 `MarkViewStateChanged()`。文件沒有 `GraphViewState` 時不能建立群組。
- **框由可見成員目前的外框當場算出**（`NodeGroupHull`：外框加內距，標題列與展開中的註解貼在上方，有最小尺寸），不存起來。節點高度每次重建圖都重新量過，所以 List 增減、折疊都不需要另外掛更新點。不要在建圖或繪製時寫回 `Rect`，否則展開 List 會讓文件變成未存檔；它只在編輯群組時寫回（建立、整組移動、成員進出、收合前）。
- 沒有可見成員時：收合中只剩標題列（和展開中的註解），寬度用 `Rect`；成員都被 ⊖ 收起時用 `Rect`；畫布上完全沒有成員（`HasAnyMember`）才退回預設尺寸（`EmptyNodeGroupSize`，17×5 格＝340×100）。收合中的框不是成員外框，成員進出與整組移動都不能把它寫回成 `Rect` 的大小。

**成員**

- **成員以記錄為準，只因拖放而改變。** 開始拖節點時把每個群組的框凍結在拖曳前（`FreezeNodeGroupRects`），放手時滑鼠落在哪個凍結框（含標題列，取最上層）就把被拖的節點全部收進去，落在框外就移出（`ApplyDropMembership`）。一顆節點只屬於一個群組。不要改回用節點座標判斷，也不要在尺寸變化後重查成員。
- 找不到的成員 Id 直接略過，不在建圖時清掉。全畫布的整理版面、複製/貼上都不處理群組。

**繪製與顏色**

- 群組在連線與節點之前，用自己的縮放畫布畫（`DrawNodeGroups`）。游標在節點上時，群組這一輪看到的是 `Ignore`，標題列的控制項不能搶走節點的點擊。互動優先順序：接點 → 節點 → 連線 → 群組標題列 → 空白框選。
- 群組色：預設取主題 `nodeGroupPalette`（群組存索引，跟著主題換）；自訂色存成不透明，不跟主題走。成員節點本體混入群組色（`HGStyles.NodeGroupBody`），本體左緣另畫 3px 色條（`DrawNodeGroupStripe`，畫在節點之後，縮小畫面時仍認得出）；Header 不染。框底、標題列用群組色壓透明度，外框用實色。
- 換色入口只有標題列左端的色塊：開 `HGNodeGroupColorPopup`（上排主題調色盤、下排色相／飽和／明度滑桿）。自訂色不用 `EditorGUI.ColorField`：它會另開 Unity 顏色選擇器，`PopupWindow` 失焦就關，選的顏色回不來。面板回呼用群組 Id 找物件（面板開著時 Undo 可能換掉物件）。Popup 一律走視窗的 `RequestPopup`，排到 OnGUI 結尾才開。
- 有成員被收起時，成員數寫「看得到/全部」；群組框本身不因成員被收起而變樣。

**標題列與註解**

- 標題列只有一列，由左往右：色塊 → 收合 `▾/▸` → 分頁 → 「＋」→（右端）成員數 → 工具列提示 `▴`。群組沒有另外的標題文字，第一頁的名字就是群組名；寬度下限是 `NodeGroupTabStripWidth`。兩端內容固定內縮 `NodeGroupHeaderPortInset`（接點半徑＋3）：收合群組的殘影指向標題列兩端的框邊，線頭不壓到色塊與 `▴`。
- 註解與節點同一套：滑入標題列在右上方展開工具列（`nodeGroupActionsId`，拉線、拖曳、框選、游標在節點上時不展開），`✎` 開關註解框。註解內容存在 `GraphNodeGroup.Title`（欄位名沿用舊資料），內容等於舊預設名「群組」或空白時視為沒有註解（`NodeGroupNote`）。有內容預設展開，收起記在 `GraphViewState` 的註解收合（key＝群組 Id，走 `SetNoteCollapsed`）；剛按開的空框（`nodeGroupNoteOpenId`）只跟著選取中的群組活著。編輯內容走 `MarkViewStateChanged()`。
- 註解框畫在框內、標題列正下方（`NodeGroupNoteRect`），群組收合時照樣顯示：收合的框＝標題列＋註解。成員區上方的高度一律問 `NodeGroupTopInset`（標題列＋展開中的註解），不要直接用 `NodeGroupHeaderHeight`；收合時它就是整個框的高度。節點註解維持在節點本體最下面。
- 群組沒有 Enable／停用，分頁也不停用節點：Slot 求值只讀 `GraphNode.Disabled`，看不到版面資料。

**操作**

- 拖標題列會以整格為單位移動全部成員（包括被收起而隱藏的成員）；拖曳中只改暫存框與節點的顯示座標，放開才寫回，Undo 算一步。在分頁上按下也是整組拖曳的起點（`BeginNodeGroupDrag`＋`nodeGroupTabClick`），放開時沒有位移才切到那一頁（`EndNodeGroupDrag`）。
- 群組可以被選取（`selectedNodeGroupId`，用 Id 記，純視圖狀態）：左鍵或右鍵按在標題列會選取群組並清掉節點選取；左鍵按在其他地方、Ctrl+A 會放掉群組選取。Delete 時選著群組就只刪群組、成員節點保留，沒選群組才刪節點。
- 右鍵選單的全畫布段一律是「聚焦全部節點 → 整理版面」，每個選單（節點、空白處、群組標題列、群組內部空白）都有，而且永遠指整張畫布。群組範圍另外寫成「聚焦此群組（`FrameNodeGroup`）→ 整理此群組（`ArrangeNodeGroup`）」，不借用同一個字；不要用停用的選單項目當標題（看起來像停用指令，名稱含 `/` 還會變成子選單）。群組標題列右鍵：刪除（只刪群組）→ 此群組兩項 → 全畫布兩項；換色不放右鍵。群組內部空白右鍵：建立項目 → 此群組兩項 → 全畫布兩項；建立公式／動作、新增 root 節點都會同一步加入該群組（`CreateOrphan(…, group)`、`AddTimingGroup(…, joinGroup)`），不提供建立群組。
- `ArrangeNodeGroup` 只排這個群組的可見成員，留在成員原本的左上角：依成員之間的父子關係分欄（父在左），同一欄照目前上下順序排。不要改成呼叫全畫布的 `ResetLayout`／`AutoLayout`，那會把成員排到群組外。

**收合與分頁：群組關掉成員（只影響顯示）**

- 群組收合（標題列 `▾/▸`）與非作用中分頁是同一件事：成員被群組「關掉」，只影響顯示，照樣執行、照樣驗證。群組收合時全部成員都關掉；有分頁時非作用中分頁的成員關掉。`CollectGroupOffMembers` 在 `ApplyVisibility` 開頭把它們記進 `groupOffMembers`。
- **隱藏跟著歸屬走，不沿引用傳播**：`MarkVisibleFrom` 穿越所有 Group 成員與 HGTab 欄位，只由明確的 Slot ⊖ 收起阻斷引用路徑。一般可達性或 solo 算完後，`HideGroupOffMembers` 只把 `groupOffMembers` 的直接成員隱藏。外部來源及其子樹保留；要讓來源跟著 Group 隱藏，必須把它加入 Group 的對應頁。
- **連線只在可見端畫淡出虛線**：一端是被關掉的直接成員時（`IsGroupOffLink`），整條實線不畫，由 `DrawContainerHiddenGhost` 逐端檢查，只在可見端畫殘影。可見端可以是外部欄位，也可以是外部來源／Property 接收端，不依輸入輸出角色猜。方向朝隱藏端原本的接點；隱藏端所在群組收合時改朝標題列框邊。隱藏端不畫殘影，兩端皆隱藏則都不畫；殘影不參與剪線命中。`MarkHiddenSlots` 略過 `groupOffMembers`，容器隱藏不讓父欄位畫成 +。
- 標題列兩端不是接點：不畫 ◎、不能起手，也不能把線放進群組。沒有連線會接到標題列上。
- 群組展開時被群組外欄位 ⊖ 收起的成員照一般節點處理：殘影直接指向它的接點（`DrawLinkGhosts`），父欄位被藏起來的線不畫。
- `RevealNode`（Console、搜尋跳轉）會先展開節點所在的群組並切到它的分頁（`ExpandNodeGroupOf`）。

**分頁（Tab）**

- 資料在 `GraphNodeGroup`：`Tabs`（`GraphNodeGroupTab`：名稱與記在這一頁的成員 Id）與 `ActiveTab`。少於兩頁時所有成員都顯示（`HasTabs` 為 false）；成員沒記在任何一頁時算第一頁（`TabOf`）。`SetMember` 加入的新成員進作用中的那一頁，所以拖放、群組內建立節點都不必另外指定頁。`RemoveTab` 讓成員回第一頁，最後一頁不能刪。第一次新增分頁時要連第一頁一起建（`AddNodeGroupTab`）；沒有分頁資料的「分頁 1」改名時才建出那一頁。
- 分頁排在標題列內（從 `NodeGroupTabStart` 起），常駐至少一頁（`NodeGroupTabCount`），最後面的「＋」新增分頁，新增不放右鍵；收合時只畫作用中的那一頁，其餘寫成「+N」。
- 切頁是版面修改；非作用中分頁的成員走上面「群組關掉成員」那套。因分頁而藏的群組成員另外記在 `tabHiddenMembers`，**框與成員數仍把它們算成看得到**；被 ⊖ 收起的成員不記。框因此包住所有分頁的成員，切分頁時大小與標題列位置不變。
- 分頁標籤的按下、雙擊改名（site `nodeGroupTab`）、右鍵選單都在 `DrawNodeGroupTabs` 處理，比 `HandleCanvasInput` 先拿到事件。拖節點放在標籤上＝搬到那一頁並切過去（`NodeGroupTabAt`，在 `ApplyDropMembership` 裡）。`ExpandNodeGroupOf` 同時處理收合與切頁。

### 5.5 診斷欄位定位

- Console 的 `JumpTo` 是欄位定位：先依診斷切到正確焦點（Action 診斷回全部 root），再用 `TryFindIssueTarget` 找目前這一代的列。`NodeId + FieldPath` 必須同時使用；無 FieldPath 的 Core 診斷優先用它原本的 Slot 找持有者，不能只跳到被引用的來源 Node。只有 FieldPath 的外部診斷必須在目前焦點唯一，否則通知無法唯一定位。
- `ResolveDiagnosticLocations` 在每次重建重新解析欄位，即使已找到 Node 也會解析 FieldPath；不保留舊列或把其他焦點的同名欄位誤配到目前畫布。`HGGraph.MakeNodeForObject` 替該節點建列時產生的 metadata 診斷補上 NodeId，兩顆同型別節點的相同欄位路徑因此可區分。
- `FocusIssueTarget` 展開被隱藏節點的 Group／祖先路徑，再用 `RevealRowContainers` 切到欄位所屬 HGTab、展開祖先 Foldout／List；重建後以穩定 NodeId／欄位路徑重新取列，再置中欄位。純值欄位沒有 Slot 也能定位。實際展開走原有版面修改；ShowIf 條件不會為定位而改寫，欄位缺失時退回節點並通知。
- 欄位框以 `NodeBorderSelected` 短暫高亮 1.5 秒。視窗只保存焦點 Id、NodeId、欄位路徑與到期時間，無 Dirty／Undo；換焦點或清空文件時清除。
- `FocusDocumentNode` 仍是節點定位：已可見的來源只選取置中，不為了它切父層 HGTab。`RevealNode` 與診斷定位共用 `RevealRowContainers`，展開清單元素時同時處理清單折疊。

### 5.6 節點原始碼定位

- 節點右鍵「編輯程式」以實際內容的 Type 呼叫 `HGScriptLocator.Open`，只在點擊後查找，不在建立選單時掃描。
- 檔名候選與組件資料夾回退搜尋皆須用 `CompilationPipeline.GetAssemblyNameFromScriptPath` 核對目標組件，再比對完整 namespace、外層型別及泛型參數個數；不可只用短類名選第一個宣告。
- 宣告定位略過註解、一般／逐字字串與字元 literal，保留原始行號；支援區塊／檔案層級 namespace、巢狀 namespace 與型別。此處是文字定位，不是完整 C# 編譯器／條件編譯求值器。
- 找不到匹配來源時回報目標完整型別，不回退至其他 namespace 或組件的同名類別。快取依 Type 隔離，Domain Reload 後重建。

### 5.7 共用候選目錄與控制項

- `[HGOptions("LibraryId")]` 標記一般欄位。`T` 單選，`List<T>` 多選；值型別支援 `HGValueField` 的值型別、`string` 與 Unity 物件引用。資料仍保存原值／原資產引用，不增加序列化包裝型別。此功能走反射建列；完整 metadata descriptor 與 Slot 不使用此 Attribute。
- `[HGCatalog("LibraryId", Group = "可選整批分組")]` 標在靜態欄位、可讀靜態屬性或無參數靜態方法；回傳 `IEnumerable<T>` 或 `IEnumerable<HGCatalogEntry<T>>`（含 List／陣列等實作）。`HGCatalogEntry<T>(value, label, tooltip)` 是顯示描述，透過 `IHGCatalogEntry` 讀取；只將 Value 寫入圖內欄位。目錄由 HGOptions 與 HGSpinner 共用。來源可位於 Editor 組件，也可跨 class／assembly 合併。只讀來源應在編輯模式可用，不可依賴 Play 初始化、修改圖或資產；來源需為有限集合。
- 同庫的實際值型別 T 必須一致，並可指派到欄位元素型別；一般值與描述元素可混用，不做字串／數值隱式轉型。候選依 Value 的 `Equals` 去重，來源依完整型別與成員名稱排序、各來源保留列舉順序；重複值取先遇到的整份顯示資料。同 Label 不同 Value 仍是不同選項。
- Label 空白時使用原始值文字（一般值 ToString、Unity 物件名稱）。選單與收起欄位顯示 Label；選單以淡色補不同於 Label 的原始值，搜尋比對 Label、原始值及來源／分組。tooltip 補逐項說明、原始值、來源及資產路徑；未知值保留原值顯示。
- `HGOptionsCatalog` 依（目錄 ID、值型別）共用唯讀 `IReadOnlyList<Entry>` 快照；TryGet 在來源版本一致時回傳同一實例，不重新列舉、排序或建立候選。開關視窗、切圖、建列、Undo 與修改圖內容不清除此快取。首次需要或 Domain Reload 後仍須建立索引及快照。
- 動態來源在 HGCatalog 指定 `RevisionMember = nameof(版本成員)`，指向同類的靜態欄位、可讀屬性或無參數方法。版本讀取必須便宜、無副作用且回傳可用 Equals 比較的不可變版本值；內容、Label、Tooltip、Group 或資產有效性改變時都須改版。來源可能重建時把實例身分與版本一起回傳，不能只比較重設後可能重複的計數。未指定 RevisionMember 表示固定來源，快照保留至 Domain Reload。多來源合併庫任一版本改變就重建整份快照。
- HGOptions 每次顯示只檢查版本並取得共用快照；Popup 開啟時取同一份快照，提交前重新確認來源未改版，過期時停止這次寫入並提示重開。HGSpinner 在 Layout／量測取得快照；版本改變取消塗選、重新量測節點與幾何，寫回前也檢查快照一致。更新顯示不改資料、Dirty 或 Undo。
- 型別衝突、null／Missing 或 iterator 例外不暴露部分候選；失敗結果也按版本快取，避免每次重繪重跑失敗來源。版本改變才重新嘗試列舉。版本讀取本身失敗則回報錯誤與空候選，不沿用舊資料冒充最新結果。
- 來源索引只掃 GraphKit 本身與直接引用 GraphKit 的已載入非動態組件；保留欄位、屬性與方法來源，來源身分排序不變。Profiler 的 `GraphKit.Catalog.Discover` 與 `GraphKit.Catalog.BuildSnapshot` 分別量測來源索引與候選列舉；不以程式路徑減少推論實際耗時改善。
- 單選點選後寫回並關閉；多選每次勾選、取消勾選或清空立即以一次內容交易寫回，保持 Popup 開啟供連選，每次操作可獨立 Undo。Esc／失焦只關閉，不撤回已寫入內容；僅開啟或搜尋不修改。未在候選內的既有值在選單標示並保留；清單可取消勾選移除，不在打開時自動清理或去重舊資料。
- Popup 寬度依候選文字限制於 260～420px，高度按開啟時的候選數量配置，最多顯示 12 列後捲動；搜尋不縮放視窗，改搜尋字時回到清單頂端。選項每列 24px，底部保留已選數量與清空。
- 多選成功寫回後同步重建圖，以同一 Target／Field／Path 重新取得列並採納這次重建的 generation；不得沿用舊 HGRow。外部 Undo／切焦點／重建仍拒絕過期回呼，找不到同一欄位時停止連選並要求重開。
- `AllowEmpty = true` 為單一參考型別提供清除（string 寫空字串、Unity 引用寫 null）；清單可直接清空。候選庫本身不接受 null。一般數值只能選候選，不提供手填備援。
- Popup 經 `RequestPopup(GraphToWindowRect(...))` 在結束縮放後開啟。列的繪製 Rect 已含 pan，傳給 GraphToWindowRect 前須先減掉 pan 還原 graph space，不能重複平移。套用前核對 model／focus／graph generation 與待重建狀態；切圖、Undo 或重建後拒絕舊 Popup 寫回。寫回走 `TryMutateContent` 與 `AfterValueEdit`，Owner／獨立資產各自使用既有 Undo 與 dirty 路由。
- `[HGEnum]` 是 enum 按鈕列；`HGOptions` 是一般值的搜尋選單，兩者不組合成位元運算。Slot 的常數模式未接入候選庫，標在 Slot 上會產生配置診斷。

```csharp
[HGCatalog("DamagePresets", Group = "常用")]
private static IEnumerable<int> DamagePresets => new[] { 5, 10, 20 };

[SerializeField, HGOptions("DamagePresets")]
private int damage;

[HGCatalog("Levels")]
private static IEnumerable<HGCatalogEntry<int>> Levels => new[]
{
    new HGCatalogEntry<int>(1, "簡單", "適合初次遊玩"),
    new HGCatalogEntry<int>(2, "普通"),
    new HGCatalogEntry<int>(3, "困難"),
};

[SerializeField, HGOptions("Levels")]
private int level;

[SerializeField, HGOptions("Tags")]
private List<string> tags;
```

#### Spinner 數量格位

- `[HGSpinner("LibraryId", countMin = 0, countMax = 1)]` 標記一般值 `List<T>` 或一維 `T[]`，T 沿用候選值型別規則。介面將重複值呈現為數量，只適用不依賴集合順序的欄位；不改欄位儲存型別。不得與 HGOptions 並用、不可標在 Slot，完整 metadata descriptor 不使用此 Attribute。錯誤型別、空目錄名稱及非 `0 ≤ CountMin ≤ CountMax` 會產生配置診斷。
- 標題右側提供「顯示 N 格」Slider，預設 5 格（不超過候選總數），可調 1～全部候選；候選包含既有未知值。改顯示數量時盡量保留目前視窗中心。格位等分整個可用寬度，欄距上限 8px，窄欄按比例縮小；不保留固定欄寬的兩側剩餘空間。
- 欄位標題下方以圓角近黑底框包住格位至位置 Slider。外框沿節點內容左右各 4px；巢狀左縮排與清單刪除鈕另依列結構計入，不預留純值列沒有的接點空間。框內左右內距 6px；數量框最多 40×24px，上下箭頭無外框，三者共用同一中心線。Label 按目前欄寬量測整份目錄（含未知值），短標籤只留一行、長標籤最多兩行，移動位置 Slider 不跳高度。完整名稱保留於 Tooltip；位置 Slider 緊接 Label 下方 4px。HGGraph.SpinnerRect 與 HGSpinnerField.MeasureHeight 共用量測／繪製尺寸。
- 樣式與黑底由 HGStyles 管理，黑底從主題 fieldBackground 壓暗衍生並隨主題重建。顯示密度變更只重算節點尺寸、作廢該節點的列幾何快取，不重建圖、不寫內容／Undo。使用者調整密度時立即寫入 EditorPrefs 的 `HaruGraph.Spinner.Columns.<LibraryId>`，按候選目錄共用本機偏好；建列時讀取，未設定預設 5。重開視窗、重載或 Undo 重建均保留偏好，不需圖的存檔；候選暫時不足只限制當次顯示數，不覆寫偏好。一般內容重建僅依焦點 Id／NodeId／FieldPath 恢復暫態觀看位置，清除互動視圖時重設位置。HideLabel 只隱藏欄位名稱，密度控制列仍保留。
- 底部只有全寬位置 Slider，逐格移動可見候選視窗，候選全數可見時停用；不提供左右翻頁按鈕或資訊圖示。Slider 滑入提示顯示可見索引與全部已選候選摘要，數量越界在該格以錯誤字色與 Tooltip 呈現。第一次定位至第一個已選值附近，無選取時置於目錄中段。兩個 Slider 都不進資料、Dirty 或 Undo，拖曳塗選期間停用。
- 箭頭以一步調整數量，達邊界停用；既有越界數量仍原樣顯示並警示，只有使用者編輯該格才修正。CountMin 是每個候選的編輯下限，開圖不自動補值或清理資料。點中央格切換下限與下限加一（上限封頂）；拖曳按起始格決定塗選或取消，塗選保留既有較高數量，取消降至下限。
- 拖曳只改 UI 預覽，MouseUp 一次寫回；Esc、失焦、重建、切圖與 Undo 取消未提交預覽並釋放 hotControl。寫回使用 TryMutateContent／AfterValueEdit，整次拖曳一步 Undo，箭頭每次獨立一步。數量框間的留白不接受起手點擊；拖過多格仍補齊中間格。繪製途中不重建圖；一般內容重建後以焦點 Id／NodeId／FieldPath 恢復暫態顯示位置，切圖／Undo 清除。
- 未知既有值追加為警告格，保留實際值並允許減少或取消，不允許增加。其他格的修改不清除未知值、不去重或重新排序原有項目；減少從尾端移除指定值，增加追加至尾端。目錄失敗停止編輯並顯示錯誤，不以部分候選覆蓋資料。

```csharp
[SerializeField, HGSpinner("Levels", 0, 9)]
private List<int> levelCounts;
```

### 5.8 Domain Reload 暫存與還原

- 工作副本 `HGModel` 不序列化。`StashForReload`（`beforeAssemblyReload`）把綁定對象、documentId、是否需要 Tool、視角、鎖定、Token 焦點 Id 收進視窗的 `reload*` 序列化欄位；Owner 有未存修改時另存 `JsonUtility.ToJson(model.Data)`。這些欄位只在重載前填入，接回或放棄後由 `ClearReloadStash` 清空。
- 草稿走 Unity 的序列化規則，保留的內容等同「存檔再讀回」：`[NonSerialized]` 與 Unity 不序列化的欄位不保留，Undo／Redo 歷程不保留。型別在這次編譯中消失的 SerializeReference 內容無法還原。
- 資產焦點的未存草稿寫進一份 `HideAndDontSave` 的資產複本（`CreateAssetStash`，寫入步驟同 `SaveAsset`），重載後 `ApplyAssetStash` 以 `ApplyAssetState` 換回工作副本並標未存檔；複本銷毀前要 `AssetGraphSchema.InvalidateCache`。原資產不動。資產內的 Token 子畫布不還原，回到資產本體。
- `OnEnable` 發現 `reloadPending` 時以 `EditorApplication.update` 輪詢 `RestoreAfterReload`（`PollReloadRestore`，最多 10 秒）：實測重載期間登記的 `delayCall` 接不回來，而且 Tool 的解析器要等它的 `[InitializeOnLoad]` 跑完才存在，所以找不到解析器時先重試、到期才提示。流程：非 Tool 入口直接 `Bind`，Tool 入口向已登記的解析器要 binding 與 context 再 `BindDocument`。實際接回在 `BindOwner` 成功後的 `AdoptReloadStash`，所以使用者自己從原 Tool 重新開啟也會還原。綁到不同 Owner／documentId 時放棄暫存並寫 Console，不把草稿套到別的文件。
- `HGModel.AdoptDraft` 只接受與目前副本同型別的脫離文件：換掉 `Data`、重開歷程、標 Dirty，版本守衛沿用這次綁定讀到的 Owner 狀態。
- 暫存只在同一個 Editor 行程內有效（`SessionState` 的 `HaruGraph.Reload.Alive`）：版面檔帶到下一次啟動的殘留直接丟棄，因為草稿裡的 Unity 物件引用是 InstanceID。
- `StashForReload` 的退訂在 `OnDestroy`，不在 `OnDisable`，暫存不依賴重載時兩者的先後。新增需要跨重載保留的視窗狀態時，加進這組 `reload*` 欄位與 `AdoptReloadStash`，不要讓 `HGModel` 或焦點物件本身變成序列化欄位。

### 5.9 索引與值欄位

- `HGOwnerIndex` 只查「帶圖文件欄位的 ScriptableObject 型別」各有哪些資產（型別清單每個 Domain 算一次），不逐一檢查專案裡所有 ScriptableObject；`projectChanged` 之後它會被引用清單重算。Owner 與資產索引的進度條都不可取消：掃到一半的結果會被當成完整索引。
- `GraphDeepCopy` 按型別快取欄位清單；複製範圍不變（所有非 `[NonSerialized]`、非 readonly 的實例欄位）。
- 視窗手動輸入的 int／float 依欄位的 `[Range]`／`[Min]` 夾回範圍（`HGValueField.ClampToFieldRange`），視窗命令 `SetFlowValue` 則是拒絕越界值。`uint` 用整數夾值，不可改回 `Mathf.Clamp`（long 會落到 float 多載而失去精度）。
- descriptor 欄位的繪製例外會記成 drawer 失敗，但 `ExitGUIException` 必須原樣往外丟：物件選取器、顏色、曲線與漸層開啟時 Unity 用它中止這一輪 GUI。

### 5.10 截圖專用視窗

`OpenCaptureView` 另開一個 `captureOnly` 的 `HaruGraphWindow` 給工具截圖，不動使用者已開的視窗。它以不取得焦點的 Tooltip 模式開啟，避免把 Unity 拉到前景；原生視窗維持最小尺寸，只放大內部 View 來繪製；內部 API 不存在時回傳 null，不退回會搶焦點的開法。它鎖定選取、不存偏好與面板版面、不參與 Domain Reload 暫存、`hasUnsavedChanges` 恆為 false，由呼叫端以 `CloseCaptureView` 關閉。新增任何「視窗關閉／停用時寫入」或「回應外部事件」的行為時，要一併考慮 `captureOnly`。

## 6. 串接 GraphKit（給 Tool 作者）

### 6.1 開啟文件

- 已知欄位時用 `HaruGraphWindow.OpenForDocument(owner, new HGDocumentBinding<TDocument>(documentId, get, set, create), context)`。每個文件欄位一個 binding、一個穩定的 `documentId`。
- `HaruGraphWindow.OpenFor(owner)` 是 legacy 入口，只接受恰好一個 `IGraphDocument` 欄位的 Owner。
- binding 的 setter 只能指派傳入的文件引用，不可原地修改舊文件或其他 Owner 資料，並要能接受 null。需要偵測原地外部修改時，提供無副作用的 `readRevision`，並在每個外部修改入口維護它。
- context 與 binding 持有委派，不會跨 Domain Reload 保存。Tool 在 `[InitializeOnLoad]` 以 `HaruGraphWindow.RegisterReloadResolver` 登記 `HGReloadBindingResolver`，視窗重載後才能自動接回原文件（§5.8）；解析器只處理自己認得的 Owner／documentId，其餘回 false。沒有解析器認得時，仍要從 Tool 入口重開。
- 明確 binding 只用於該次入口指定的 Owner；session 內切換到其他 Owner 時重新探索其唯一文件欄位，不沿用前一個 Owner 的 getter／setter。同一 Owner 的 session 導航保留目前 binding；多文件 Owner 須由 Tool 明確指定文件。
- 視窗先在候選 Model 完成綁定及 root adapter 設定，成功才替換目前 Model／binding／active context 並清除焦點與互動狀態。綁定失敗保留原工作副本、歷程、資產焦點與命令有效性。

### 6.2 擴充點

| 需求 | 用法 |
|---|---|
| 自訂 Port | `IHGEditorExtensionProvider` 在 `HGPortBuildContext` 內 `AddInput`／`AddOutput`／`AddAggregate`；需要別名時 `AddInputAlias`／`AddOutputAlias` 再 `SelectPrimaryInput`／`SelectPrimaryOutput`（每個 Slot／來源只能選一次） |
| 自訂節點欄位描述 | `IHGEditorMetadataProvider` 提供完整 `HGNodeDescriptor`；提供後完整取代該型別的反射欄位 |
| 自訂值型別的輸入框 | `HGValueDrawer<T>`／`IHGValueDrawer`；**不要把領域型別加進 `HGValueField`** |
| 領域驗證 | Editor 端 `IHGEditorDiagnosticProvider`，或 Runtime Owner 實作 `IGraphDomainDiagnostics`，回傳 `GraphDiagnostic` |
| 非視窗編輯 | `HGDocumentSession<TDocument>.TryOpen` → `CreatePortRegistry` → `Connect`／`Disconnect`／`ReconnectInput`／`ReplaceSource`／`DeleteNode`／`EditValue` → `Commit` 或 `Cancel` |
| 非視窗清單新增 | `HGPortRegistry.AddListAppend(key, list, elementType, ownerNode, presentation)` 後 `Connect`：尾端新增一項並接上，一步 Undo。接受規則固定是元素型別的一般規則加「來源不可回頭用到 ownerNode」，不收自訂 policy；清單必須屬於 session 工作副本。PropertySlot 清單不支援（非視窗 session 本來就不處理 Property 寫入線） |
| 操作實際視窗 | `window.GetDocumentCommands()` 取得 `HGWindowSession`，`Query()` 讀快照，命令走視窗同一套交易 |

- Provider 只拿有界的描述與 builder，拿不到 live 的 `HGNodeView`／`HGRow`／`HGPort`。
- registry、Port key 與 handle 只在所屬 session 的目前 generation 有效；每次成功的命令、Undo、Redo、Commit、Cancel 之後都要重建 registry。

### 6.3 提交安全與遺失型別

#### 唯讀文件快照

非視窗 `HGDocumentSession.RunAtomic(Func<bool>)` 在隔離工作副本上組合多個公開命令。callback 必須在任一命令拒絕時回傳 false；例外或 false 會回復文件、Dirty 與原有 Undo／Redo，generation 單調遞增而不回復。成功修改只保留一筆 Undo，NoChange 不新增歷程。執行中禁止 Commit／CommitAssetPreservingOwner／Cancel／Undo／Redo／巢狀 RunAtomic；即使 callback 忽略這些拒絕，整批仍拒絕。呼叫端不得跨 generation 快取副本物件或接點。此保證不涵蓋 callback 對外部 Owner、引用資產、場景或檔案的副作用；不得視為跨資產或磁碟交易。

非視窗 `HGDocumentSession.ConfigureNode` 僅接受文件所持有的 GraphNode，更新 disabled、備註與手動座標／ClearPos，保留身分與接線。disabled 實際變化才撤銷內容驗證，純備註／位置為 layout-only；相同值 NoChange。位置須有限，設定與清除位置互斥，備註上限 16384 字元。`SetGroupRect` 僅改文件所有群組的矩形，不移動成員；尺寸非負且所有分量／邊界有限，純版面修改保留內容驗證。兩者沿用 Guard／Apply 與批次、Undo／Redo，不寫 Owner 正本。

非視窗 `HGDocumentSession.DuplicateNodes` 複製 1..64 個文件所有、ID 唯一的載體到明確 Root／Token scope。與畫布共用 `HGModel.CloneSubgraph`，選取內部 Slot 線保留，組外 Slot 線清除；Token／Property 定義與 Unity Asset 引用共用，內嵌內容與 caller bindings 深複製。新載體 ID 依輸入順序回傳，手動位置加有限 offset，無手動位置者維持原狀。只放根至目標候選池，session 為無根循環補可達入口，不複製群組或改寫原件接線。整段沿用 Apply 的 Undo／失敗回復與內容驗證失效。

`HGDocumentSession.Layout` 提供群組註解／自訂色（ConfigureGroup）、分頁增刪改名／作用頁／成員換頁（EditGroupTab）、多節點錨點排列（LayoutNodes）與整組複製（DuplicateGroup）。分頁沿用 GraphNodeGroup 契約，最多 32 頁，最後一頁不可刪；刪頁成員回第一頁，顏色 alpha 存成 1。排列限 1..64 個文件所有節點，模式為 translate、align_x/y、distribute_x/y、grid、clear；非 grid／clear 需有限手動位置，網格間距為正、欄數 1..64，溢位拒絕，純版面不撤銷內容驗證。整組複製限 64 明確成員，保留群組頁／成員歸屬／外觀，拒絕缺失或歧義成員；與 DuplicateNodes 共用非交易內部 CloneNodesIntoPool，在一次 Apply 中完成，適用外層 RunAtomic。含節點的複製撤銷內容驗證，空群組外觀複製為 layout-only。不測量畫布節點尺寸、不自動更新群組框、不跨文件。

非視窗 `HGDocumentSession.ConfigureAssetParameter` 僅修改 session 所有的 Asset 載體，以現行 schema 的族＋名稱建立或設定呼叫端 binding。新 Slot 使用宣告型別實例，不複製來源資產運算；關閉覆蓋保留內容，設定 fallback 須同時啟用，交易沿用 Apply／Guard 與 Undo。來源資產版本與保存衝突由外部消費端檢查，核心命令不提供跨資產原子性。

Unity `Rect`／`RectInt` 以明確的 x／y／width／height 欄位輸出 native-json，Vector2Int／Vector3Int 以明確的整數座標輸出，保留有正負號的尺寸；不可將 boxed Rect 的空 JSON 當成完整矩形，也不可用正規化 bounds 取代原始值。群組矩形參與完整快照與指紋，其他無法表示的 native 值仍須標記 incomplete。

非視窗 Agent 使用 `TryOpenPreservingOwner`，除了 Unity missing types 也拒絕 `HGMissingTypeCleanup.HasLostContent`，完全跳過 Owner 清理；副本仍沿用 Token 清理。原本 TryOpen 不改行為。`CommitAssetPreservingOwner` 要求持久 Owner、版本檢查通過且來源／草稿沒有遺失內容，只保存 Owner 所屬資產檔案，包含同檔子資產，不呼叫全域 SaveAssets。提交前先複製撤銷驗證後的持久內容作為後續隔離草稿，成功再採納；失敗保留草稿／歷程。呼叫端仍須檢查整檔基線、Dirty、同檔視窗草稿及磁碟變動，不能將此核心方法當成完整外部交易協定。

`HGDocumentSession.FindInlineBody(nodeId)` 供命令端以既有載體 ID 解析當前工作副本的 inline body；空／不存在／非 inline 回 null，重複 ID 拒絕。走序列化欄位，不補 ID、不經 lazy getter、不進外部 Unity 資產，上限 20000 物件／200000 欄位與清單元素。Undo／Redo 會更換副本，呼叫端必須檢查 generation 後重新解析，不能重用上次 body。修改仍須經 EditValue 等 session 命令，而非直接寫入找到的物件。

現有視窗可用 `TryGetDocumentInspectionInfo` 取得綁定 Owner、binding DocumentId 與文件 Dirty，再用 `CaptureDocumentSnapshot` 擷取完整 `HGModel.Data`，Source 為 `window_working_copy`。不呼叫 EnsureGraph、不開啟／切換 session、不依賴可見畫布；沒有綁定文件時回 null。此入口不包含下鑽共用資產的獨立草稿，也不把 binding ID 當作資產欄位探索 ID。消費端自行限制 Editor 狀態、檢查 Owner missing types，快照不能當成可寫 handle 或提交版本。

`HGDocumentInspection.Capture(document, source)` 接受 `IGraphDocument` 或 `IGraphAsset`，產生與來源脫離的 `HGDocumentSnapshot`。它透過既有 `HGReflect.Fields` 讀序列化欄位，不開 session、不呼叫文件 getter／Verify／DeepCopy、不清理型別或 Token、不補 ID、不寫回。包含隱藏欄位、候選池、全部庫、清單順序與版面資料，不受目前畫布焦點／可見性限制。

Records 是正規化物件表，reference 欄位以 snapshot-local Key 指向同一表，共用與循環保留；StableId 另帶原始節點／Token／Property ID。Key 不能跨快照當成穩定識別。Action／Formula 依 GraphKit shape 分類，其他內容保留實際組件限定型別及宣告欄位名。此為序列化結構檢視，不包含 metadata provider 的衍生呈現或執行期狀態，也不是接線可編輯 handle。

每筆記錄的 Label／Description 使用 HGReflect 的既有型別名稱及說明規則；它們描述該記錄的型別，不取代節點引用的 Token／Property 名稱。搜尋或分類應保留 Key 與 Type，不能只依顯示名稱定位。

Unity 物件引用只回 GUID／local ID／path（非持久物件回 instance ID），不遞迴擷取外部資產。null 與空清單不同；超出物件／欄位／文字上限、不支援值或讀取失敗時 Complete=false 並附擷取診斷。呼叫端須另外檢查 Owner 的 missing managed-reference types；無法還原的內容不可稱完整。擷取診斷不代表結構驗證或玩法測試。

`DocumentFields` 僅探索直接序列化的 IGraphDocument 欄位；FieldKey 使用宣告型別＋欄位名稱避免繼承遮蔽。自訂 binding 由使用端自行解析。Source 必須由呼叫端如實標示 owner memory 或 working copy，不能將 Editor 記憶體冒充磁碟版本。快照 DTO 不保留 live graph 參照，呼叫端可獨立傳輸、分頁及計算指紋。

- 提交順序：遺失型別清理 → DeepCopy → 撤銷過期驗證 → 版本檢查 → 寫回。衝突、複製或寫入失敗不清除 Dirty；內容驗證錯誤不阻擋保存。
- 文件引用被其他入口替換時回 `Conflict`，保留工作副本與歷程。
- 遺失的 SerializeReference 型別在開圖、手動驗證、提交前自動清理，不備份、不詢問，只改記憶體並標記 Dirty。清理依 Unity 的 missing managed-reference ID 和序列化位置定位；Unity 回報 `-2` 時唯讀查詢 Owner 的 YAML `rid` 連結。**不可擴大成「刪掉所有 null」或「斷開所有不相容線」**。清理完成後可保存未完成內容；無法安全定位／清理仍拒絕提交。

### 6.4 節點屬性

#### Slot 內建設定

- Slot 的常數／預設值固定留在主列，接線後弱化顯示但仍可編輯；Union 的預設值與提示依外層 ResultType，不跟隨來源分支型別。
- Slot 自帶的序列化值欄位以 `[HGSlotSetting]` 宣告；沿用 HGLabel／HGDescription／HGShowIf、一般值控制項及欄位群組。完整 metadata descriptor 也可直接描述 Slot 設定。設定只能包含值配置，不能包含其他 Slot 接線；配置錯誤回報 `graphkit.metadata.slot-settings-input`。
- 一般 Slot 與 Union 共用同一入口；Union 同時呈現外層與 SelectedSlot 的設定。只讀取明確標記的欄位，不把內部 Node、Default 或分支儲存欄位再次展開。有可見設定才顯示主列左側箭頭，初次預設收合，展開後不增加獨立標題列；預設值、chip 與主列 Port 保持原位。
- 一般欄位、清單元素、HEAD 與資產參數綁定都在 Collect 階段統一掛入設定。設定繼承父欄位的群組／分頁／清單歸屬與 binding 鎖定；鎖定時仍可切換主列箭頭，設定值不可編輯。
- `SlotSettingsRow` 是以主列作 HeaderRow 的 Foldout，沿用 `GraphViewState._folded`／`_unfolded`；key＝節點 Id＋`<Slot 路徑>/#slot-settings/`（HEAD 路徑為 `/head`）。切換走 SetListFolded／MarkViewStateChanged，隨圖存檔、Undo／Redo／取消及重開還原；純版面不改求值或內容驗證旗標。無 IGraphViewStateOwner 時只存於視窗記憶體。

#### 共用欄位呈現

- Foldout 展開時左側導引線末端向右延伸 6px，形成淡色「└」收尾（2px 線寬，沿用 `ListRule`）。收尾與直線不重疊，保留距底部 2px 的原有位置，完全位於既有縮排區內；收合時不畫，不增加高度或改動 Grid。
- Tab 標題的實際繪製／點擊框限制在與 Foldout 共用的 `ListBandRect`（左右 2px 內距，左側加父容器縮排），使用同樣 3px 圓角。格數量測仍使用完整邏輯區域，外緣只裁去內距，不因 4px 裝飾邊距少分配一整格。
- Tab 內容在 `FinishTabs` 逐頁將整棵內容子樹縮排一層，標題列保持父層縮排；巢狀 Tab／Foldout 逐層累加。`DrawTabRow` 採相連頁籤：作用中頁籤與內容共用 `TabBody` 中性底，頁籤畫上／左右輪廓，內容以 1px 細框圈住（含短頁留白）；相鄰作用中頁籤下方的內容上框留開口，兩者連成一塊。換行時只對緊鄰內容的作用中頁籤開口，非末列的作用中頁籤用完整輪廓，不跨其他頁籤挖空。所有線都在既有 Rect 內，不加間距、不改 Grid 量測，亦不參與命中。
- `TabBody`／`TabSelected` 使用 `nodeBody`，未選頁 `TabInactive` 使用 `nodeBody` 向 `fieldBackground` 混合 60%，輪廓 `TabAccent` 使用 `nodeBody` 向 `text` 混合 22%。`TabLabel` 維持一般字重，作用中用 `buttonOnText`、未選用 `muted`，依對齊與選取狀態快取，換主題清除。Foldout 標題使用 `nodeBody` 向 `fieldBackground` 混合 35% 的中性底與一般字重亮字，保留導引線、不包內容框。配色全部由現有主題鍵衍生。
- `[HGNode(name, description, group, priority)]`（可加 `Width`，單位是 20px 格數）：節點名稱、說明、分類與排序。`Inherited = false`，**每個具體型別都要自己標**，否則節點名退回類別名。
- 欄位：`[HGLabel]`、`[HGDescription]`、`[HGHide]`（`[HideInInspector]` 視為相同）、`[HGShowIf]`（條件找不到時 fail-open 並記錄一次錯誤）、`[HGHideLabel]`、`[HGEnum]`、`[HGBool]`、`[HGFoldout]`、`[HGTab]`。
- enum 成員可標 `[HGLabel("顯示名稱")]`；Runtime 的 HGEnumLabels.GetName 共用名稱解析，未標記、Name 為空白時回成員名，未定義值回原本的 enum.ToString()。Editor 的 enum 按鈕與自訂標籤下拉共用此入口；下拉不需 `[HGEnum]`，沒有名稱覆寫時沿用原生 EnumPopup。自訂下拉按索引對應實際 enum 值；未定義值與未命名的 Flags 組合保留顯示及原值，直到選取宣告成員。enum 別名按宣告成員名解析標籤，不以顯示字串回推數值。
- `[HGTab("頁名")]` 把同一物件、同一父群組下的頁面收進同一條分頁列（`HGRowKind.Tabs`，子列是 `TabPage`）：同路徑欄位同頁，依首次出現排序，分頁列插在第一個成員的位置；未標記的欄位常駐。預設第一頁，空頁不出現，作用中頁被 `HGShowIf` 整頁隱藏時暫回第一頁，不覆寫保存的選擇。descriptor 的各 factory 同樣接受 `tab:`。
  - 標題文字對齊由 `[HGTab("頁名", Alignment = TextAnchor.MiddleLeft)]` 指定，預設 `MiddleCenter`；常用 `MiddleLeft`／`MiddleCenter`／`MiddleRight`。descriptor 各 factory 的 `tabAlignment:` 同樣預設置中。同頁的對齊與寬度採第一個可見成員建立頁面時的設定，各成員宜一致。`HGStyles.TabLabel` 依對齊快取獨立樣式、使用對稱邊距，換主題由 `ResetCache` 清除。
  - Tab 標題寬度統一用 `Width`（非負整數，20px 格數），0 表示自動；負值回報 `graphkit.metadata.tab-width-invalid` Warning 並退回自動。descriptor 各 factory 對應 `tabWidthUnits:`。同頁採第一個可見成員建立頁面時的設定。
  - `HGGraph.TabStripRect` 以節點左緣為基準：根層從 0 開始，右端使用節點完整寬度，不預留一般欄位內距與接點空間。巢狀起點只使用父容器的 `LeftPad + Depth × IndentWidth` 向上對齊格線，右端向下對齊格線；文字邊距留在各 Tab 內。極窄節點可退讓縮排以提供一格。節點本身在格線上時，Tab 左右邊界也在格線上。
  - `MeasureRows` 呼叫 `MeasureTabWidths` 以完整格數計算 `TabLayoutWidth`、`TabHeaderOffset` 與 `TabHeaderHeight`；`DrawTabRow` 直接使用量測結果，繪製與點擊共用 Rect。自動頁平分剩餘完整格子，餘格依頁面順序補給前面的自動頁，例如 10 格分三頁為 4／3／3。指定寬度超額時先保留每頁一格，剩餘按各指定頁超過一格的需求比例取整，再依頁面順序補回有小數配額的餘格。全部指定但未用滿、或尾端不足一格的空間留白。
  - 若一列連每頁一格都放不下，標題以每頁一格換行；標題高度與內容位置一起量測，所有 Tab 仍可點選，不使用小數格、不自動放大 Node。一般情況保持單列，整體可用空間由 `HGNode.Width` 決定。
  - `HGTab`／`HGFoldout` 的字串是以 `/` 分隔的完整群組路徑。`[HGTab("基本"), HGFoldout("基本/進階")]` 是 Tab 包 Foldout；`[HGFoldout("設定"), HGTab("設定/基本")]` 是 Foldout 包 Tab。同欄位並用時兩條路徑必須是嚴格的祖先／子孫關係，欄位進最深處；Attribute 順序無關。descriptor 的 `tab:`／`foldout:` 使用相同規則。
  - `FieldGroups` 先收集同一物件的群組型別宣告，再依可見欄位建立樹；`HGShowIf` 不移除型別宣告，父群組可宣告在後面的欄位。未明確宣告的中間路徑建立為 Foldout；明確的 Tab 路徑是頁面，可再包含 Tab 或 Foldout。每個父群組各有一條 Tab 列；不同父路徑的同名頁面與摺疊群組互相獨立。
  - 路徑不可有空白段（包含開頭／結尾 `/`、`//`）；同一路徑不可同時宣告成 Tab 與 Foldout。路徑衝突影響該路徑與其子孫；不合法的欄位回報 `graphkit.metadata.tab-invalid`（Warning）並畫在群組外，不丟棄欄位。整串空白頁名視為未標記。頁面由程式宣告，不提供新增／刪除／改名手勢。
  - `TabPageOwnerRow` 指向最近的頁面，頁面由 `TabStripRow` 指回分頁列；`IsTabHidden` 沿頁面祖先判定。所有頁面都建列與接線，只隱藏非作用中頁的欄位。量測取各頁最大高度，切頁不讓節點外框跳動；隱藏頁不繪製、不命中，標題列沒有代表接點。連到隱藏欄位的實線不畫，在仍可見的來源端畫淡出虛線（與 Group 共用 `DrawContainerHiddenGhost`）。
  - 與 Group 共用「只隱藏直接管理內容」：HGTab 管欄位，不管理欄位引用的 Node；`MarkVisibleFrom` 照樣穿越非作用中頁，獨占與共用來源都保留，讓其他頁可接同一顆。Node 仍遵守自身 Group、Slot ⊖ 與 solo 顯示狀態。切頁不改 Slot 引用、不停用、不改驗證或求值。
  - 跨 HGTab 殘影以「父節點 Id＋欄位另一端的實際 Port key」去重：有可見實線時省略同關係的隱藏頁殘影；只有隱藏頁引用時，依圖的連線順序留第一段可見來源端的殘影。`EnsureLinkVisuals` 在幾何／可見性快取失效時呼叫 `RebuildTabGhosts` 掃完整圖，以 `tabGhostRelations` 優先記實線、再選 `tabGhostLinks`，一般與選取層共用結果。作用中頁的多條實線、不同父節點／不同來源 Port、一般 Slot 殘影與 ListPort 扇形維持各自繪製。僅去除重複繪製，不改接線資料、Port、命中或剪線。
  - 選擇存在 `GraphViewState._fieldTabs`（`GraphFieldTabSelection`），key＝節點 Id＋`<父容器路徑>/#tabs/`，value＝頁名；`fieldTabs` 僅是重建時從正本重讀的查詢表。根層單頁列仍用 `<物件路徑>/#tabs/`，單層 Foldout 仍用 `<物件路徑>/#<群組名>`；巢狀時逐層接續父列路徑，保留單層版面 key。`SetFieldTab` → `MarkViewStateChanged()`，沿用 Owner／資產的版面 Dirty、Undo／Redo、存檔與取消；無 `IGraphViewStateOwner` 時只在視窗記憶體保存。
  - 手動切頁清除鍵盤焦點與 Port 互動、退出 solo，來源 Node 的選取保留。`RevealNode`（搜尋與 Console 定位）在目標真的隱藏時沿父欄位切換所屬頁面，再展開欄位、清單與 Foldout；定位已可見的外部來源不切換父層頁面。
- `[HGFoldout("群組名")]` 把欄位收進節點內的摺疊群組（`HGRowKind.Foldout`，對應 Odin `FoldoutGroup`）：同一個物件裡同名的欄位共用一組，群組列插在第一個成員的位置，成員接在標題列下面，與一般欄位同寬。每組各自展開／收起，可同時展開多組，預設展開；成員都沒長出列（含被 `[HGShowIf]` 整組藏掉）的群組不出現。descriptor 用各 factory 的 `foldout:` 參數。
  - 群組列的 `Height` 是整段：展開時＝標題列 ＋ 成員，收起時＝標題列。成員的 `FoldoutOwnerRow` 指向最近的群組（巢狀時外層靠群組列自己的 `FoldoutOwnerRow` 往上找）。`FinishFoldouts` 把整棵成員子樹的 `Depth` 加 1（巢狀群組逐層累加）。
  - 收起時成員壓到標題列（`CollapseRows`）並標成隱藏：接點不可見、不能起手或放線，但已接線的欄位照畫線，由標題列右緣伸出，同一組的線共用一把扇（`FoldedListOf` 先找清單鏈、再找群組鏈，回傳看得到的折疊祖先，和折疊清單走同一套 `RebuildFoldFan`）。`DrawFoldoutAnchorPort` 使用與 List 相同的 `DrawAggregatePort` 短豎線，不是 `HGPort`；純顯示出口規則見 §5.1。群組名後的 ● 是組內有錯誤。
  - 展開狀態是版面，和清單折疊共用 `listCollapse`／`GraphViewState._folded`、`_unfolded`（key＝群組列的 `CollapseKey`，路徑是 `<物件路徑>/#<群組名>`）；切換走 `SetListFolded` → `MarkViewStateChanged()`，鎖定中也能切。`DefaultCollapsed` 對一般 HGFoldout 群組是 false；Slot 設定預設收合。`RevealNode` 會沿父欄位把收起的群組一路展開。
  - 外觀：只畫標題列（`ListHeader`）與左側一條縱向導引線（`ListRule`，落在成員讓出的那格縮排裡），不畫底帶與外框。底帶＋外框是清單「凹進去的容器」的語彙；群組也用它的話，組內的清單和群組長得一樣、左緣重疊，分不出主次。只有箭頭與文字是開關，其餘空白留給拖曳節點。
  - `/` 表示群組階層，例如 `[HGFoldout("設定/進階")]` 建立兩層 Foldout；父路徑若明確宣告為 Tab 則放在該頁內。建樹完成後由內向外執行 `FinishTabs`／`FinishFoldouts`，只處理本資料物件建立的列，避免重複縮排巢狀資料物件的群組。
- `[HGEnum]` 只作用在 enum：畫成按鈕列（`[Flags]` 多選），標在 bool 上沒有效果。
- Slot 的替代 Default enum 同樣預設使用一般下拉選單，只有欄位／Slot 類別明確標記 `[HGEnum]` 或 descriptor 指定 ForceEnumButtons 才畫按鈕列；替代型別不自動啟用。下拉與按鈕皆支援成員 `[HGLabel]`。
- `[HGBool(trueLabel = "是", falseLabel = "否")]` 把 bool 畫成兩段按鈕，左 true、右 false；沒標的 bool 是 14px 勾選框。和 `[HGEnum]` 一樣可標在欄位或 Slot 類別上，走同一批入口（`HGRow.BoolButtons`，類別用 `HGReflect.BoolButtonsOf`、欄位用 `BoolButtons`，descriptor 用 `HGFieldDescriptor.Create(..., boolButtons:)`）；欄位與類別都標時文字以欄位為準，欄位沒標不能關掉類別宣告。
- `[HGEnum]` 也可標在 Slot 類別上（子類沿用）：該族的 enum 常數框在一般欄位、descriptor 欄位、清單元素、Token／資產 HEAD、資產參數綁定與變數庫都畫按鈕列。入口是 `HGGraph.SlotRow` 與變數庫面板，兩者都問 `HGReflect.HasEnumButtons(slotType)`。欄位與類別是 OR：欄位只能再開啟，不能關掉類別的宣告；後續設定 `ForceEnumButtons` 一律用 `|=`，不可覆蓋。清單欄位標 `[HGEnum]` 時，`BuildListChildren` 把旗標帶給純值元素列，元素繪製讀 `row.ForceEnumButtons`。
- 常數是清單的 FormulaSlot 已放進組合模式的來源時，不掛下面那段常數清單（`AddDefaultListRow` 直接略過），這一列才符合 `IsSimpleNodeSocket`、來源才能內放；連線模式的來源維持外部節點，保底清單照常顯示與編輯。空的（或以連線接著的）清單 Slot 仍顯示常數清單、不走槽位版面，但它是可拖入的落點（`HGGraph.IsNodeDropTarget`，落點範圍含整段常數清單）：把 Node 拖進去就改成組合模式並內放，常數清單隨之收掉；把內放的 Node 拖回畫布則變回連線模式，常數清單重新出現。
- 常數是清單的 FormulaSlot（`DefaultEditType` 本身是 `List<T>`／`T[]`，且元素 `HGValueField.CanDraw`）會在 Slot 列下方多一段常數清單，資料來源就是 `DefaultObject`，沿用清單欄位的增刪、重排與元素繪製；null 時就地補空清單。這段清單不畫自己的標題列（`HGRow.HeaderRow` 指向代畫標題的 Slot 列，底帶與外框從那一列算起），由 Slot 列的標籤畫成「`▾` 名稱 (N)」兼任折疊開關（`HGRow.DefaultListRow`）；Slot 列標籤隱藏時才保留清單自己的標題列。一般欄位、descriptor 欄位與 HEAD 來源列都會掛，資產參數綁定列與「元素本身是 Slot 的清單」不掛。變數庫裡元素畫得出輸入框的清單（純值與資產皆是）逐項用 `HGValueField` 編輯，走 `AddInitialValue`／`SetInitialItem` 命令，一律就地改容器；資產清單另外保留從 Project 拖到標題列的加入方式。
- 新增清單元素一律走 `HGListItemSource.TryCreateElement`：資產元素是空引用，**不可用 `Activator` 建立 `UnityEngine.Object`**（`GameObject` 會直接生進目前場景）。
- Slot 族：`[HGKind(name, group, priority)]`。建立公式、新增 Property、新增 Token 三個選單共用 `HGTypeIndex.FormulaKindOptions`；group 用 `/` 分多層，priority 越小越前面。同路徑同名的族附完整型別與組件名稱消歧義。Group／Priority 不影響族身分或相容性。
- 參考 `nunit.framework` 的測試組件不會出現在建立選單。

### 6.5 執行觀察

- 使用端實作 `IGraphExecutionDocument`；觀察者 `source.Observe()`，執行端每條執行鏈開一個 `GraphExecutionSession`，每次節點呼叫 `Enter(new GraphExecutionNodeKey(nodeId, scope))`，**執行內容之前** await `WaitAsync()`，之後回報 `Complete()`／`Fail()`／`Cancel()`。
- API 在主執行緒呼叫，不使用 UniTask。Hold 屬於特定 session；最後一個 observer 離開會解除 Hold。未儲存的文件、revision 不符或資產 Root 被替換時，不套用執行顏色也不能新增 Hold。

## 7. 常見修改的檢查清單

- [ ] 改的是工作副本，不是 Owner 上的文件
- [ ] 內容修改都經過 `Invalidate()`；收合版面（折疊、顯示開關、註解框）走視窗的 `Set*` 寫回 `GraphViewState` 並記成版面修改；選取、疊放、solo 等純視覺狀態只設 graphDirty＋Repaint，不標未存檔
- [ ] 換來源用 `SetBody`／`SetAsset`／`SetToken`／`SetProperty`，保留載體身分
- [ ] 斷線前考慮共用（還有別人在用的載體不能丟進候選池），失聯的載體要回候選池
- [ ] 動到參數列：量測（`MeasureRows`）和繪製（`DrawRows`）兩邊一起改
- [ ] 動到驗證規則：文件 `Verify()` 和 `HGValidator` 一起改
- [ ] 動到拉線流程：拖曳中改圖要重算相容性快取
- [ ] 選單回呼沒有使用 `Event.current`
- [ ] 新載體有 `EnsureId()`，複製有 `ResetNodeIds()`，`shared`／`skip` 集合都有考慮
- [ ] 資產焦點的修改走 `MarkAssetContentChanged()` 或 `MarkPositionsChanged()`
- [ ] 新增的視窗欄位宣告在 `HaruGraphWindow.cs`
- [ ] 沒有新增對 LogicGraph、AssetPipeline、UniTask 或使用端的引用
- [ ] 新增或改名的 `.cs` 都有 `.meta`（見 HaruKit 根目錄 `CONVENTIONS.md`）
- [ ] 本手冊與 README 已同步

### 文件快照的 Unity 空引用

`HGDocumentSnapshot` 將 Unity 比較為 null 且 InstanceID 為 0 的 Object 包裝編碼為 null；Instantiate 可產生這種 CLR 非 null 的空包裝。已銷毀且非零 ID 的引用仍編碼為 missing。這讓空引用在副本／保存來回有一致指紋，不改序列化格式，也不把真正遺失引用當成正常空值。

> Trace: verified 2026-10-30 · 使用端 `Doc/2026-10-2/REPORT_HaruGraph_MCP候選欄位與數值限制.md`（空引用回歸、另存與重匯入；集中 215 項通過）

## 8. 驗證

- `Editor/Tests/`：`HGPortTests`（Port 模型與相容）、`HGPublicConsumerTests`（只用公開 API 的非視窗與視窗命令、別名、descriptor 編輯、Undo／Redo、未完成內容保存與診斷、commit／rebind／cancel）、`GraphExecutionTests`（執行觀察與 Hold）、`HGNestedSlotTests`（內放 Node 的巢狀建圖、收合與深度上限）、`HGOptionsTests`（候選目錄快照、版本與 Spinner 數量編輯）、`HGDocumentInspectionTests`（唯讀文件快照）、`HGAgentSetupTests`（核心組件不引用 MCP／JSON、Agent skill 匯出）。
- AssetPipeline 的 `GraphKitCrossToolSessionTests` 也只透過公開 API 使用 GraphKit，可用來確認沒有破壞使用端。
- 在 Unity Test Runner 以 EditMode 執行。從 UPM 安裝時，要把套件名稱加進使用端 `Packages/manifest.json` 的 `testables` 才看得到測試。
- 手勢、IMGUI 版面、資產序列化來回，自動測試涵蓋不到，要在 Unity 實際操作確認。**沒有實際執行的測試不可回報為通過。**

> Trace: verified 2026-12-11 · 值庫（GraphStore）取代 Property 的保留開關與每實例儲存；CardsNSlots 專案內 EditMode 488 項通過、Win64 Player 腳本編譯通過。變數庫面板的值庫／Key 兩列與值庫 Inspector 尚未目視確認（預放值的存檔與重新載入已用程式確認）。

### 非視窗 Session 的結構診斷

`HGDocumentSession.ValidateStructure()` 複製目前文件，以不經 Bind／Reload 的 HGModel 診斷視圖執行 HGValidator，再收集 context 的文件與 provider 診斷。Owner 僅供唯讀脈絡；擴充不得改寫 Owner 或引用資產。此方法不清理、不呼叫 Verify、不保存，不改變草稿 generation／Dirty／Undo；例外轉為錯誤診斷。它不包含畫布重建的 metadata／port 診斷與玩法執行，亦不改變允許保存未完成圖的提交契約。

### 非視窗 Session 的組圖命令

`HGDocumentSession.Authoring` 提供 CreateNode、定義庫 CRUD／Property 設定、Slot fallback 與可變 Slot 清單、root adapter CRUD、基本版面 Group 操作。命令共用 Apply 的單步快照回復／Undo，庫命名、複製及刪除引用語意沿用 HGModel。模型的 CreateDetachedView 只接管傳入的隔離副本，不 Bind／Reload、不清理 Owner、不自己記歷程；不得把 Owner 正本傳進後再執行命令。

`CreateNodeInSlot` 在同一個 Apply 內建立載體並以組合模式放進指定的讀取 Slot，等同把新 Node 直接拖進槽位：不經候選池、不拉線；被取代的來源回候選池。相容與循環檢查由呼叫端提供的 `portSource` 包裝交給 `HGPortConnection.CheckInputSource`，不接受 PropertySlot 與清單新增接點。`ArrangeScope` 清掉一個 scope 內所有手動座標（HEAD、已接來源與候選節點），讓畫布自動排版接手，等同視窗的全畫布「整理版面」，屬純版面修改；只提供整個 scope，因為自動排版不避開仍有手動座標的節點。

`SetPropertyTarget` 為文件所持有的 PropertySlot 選擇本文件庫內相容定義，或傳入 null 清除；使用獨立引用載體，保留既有讀取者與模式。它不建立畫布 Port，走 Guard／Apply、Undo／Redo 與內容驗證失效；外部定義或外部 Slot 拒絕。

每個命令的既有物件參數必須屬於目前草稿，成功及 mutation 回復後須重取 generation／引用。新節點放入文件候選池，由呼叫者明確 Connect。Slot 清單限 List<具體 GraphSlotBase>，不接受一般庫或任意 IList；移除保留失去使用者的來源。Group 使用 Root／Token 的合法 scope、同 scope 成員互斥，純版面 Apply 不使內容驗證失效；提交規則不變。

`SetSlotDefault` 也接受文件所屬的 UnionSlotBase：型別依 DefaultEditType，僅修改外層 DefaultObject，不切換 SelectedSlot 或改分支設定。沿用 Apply／Undo／Redo；Property 的宣告 Slot 仍拒絕，改用 Property 設定命令。

> Trace: verified 2026-10-30 · 使用端 `Doc/2026-10-2/REPORT_HaruGraph_MCP隔離公式測試.md`（Union 預設值、Undo／Redo、保存重開；253 項回歸通過）

### 獨立資產的文件轉接

Editor-only `IEditableGraphAsset` 以 `GraphAssetEditState` 提供借用狀態：Input、Orphans、Tokens、Properties、ViewState、HEAD 座標。Capture 不得初始化或清理，Apply 必須先驗證再以同一組引用指派，不得保存或修改舊狀態／其他資產。一般 IGraphAsset 不自動獲得寫入能力。

`HGAssetDocument` 是不寫進資產的工作文件，整包一次 DeepCopy 保留共享；`HGAssetDocumentBinding` 要求整資產 revision，保留一個來源 envelope 身分。寫入後驗證各部分是否保留傳入引用；失敗將 envelope 設為無效，讓 HGDocumentCommitGuard 必須回復舊狀態並核對，不能只憑原 envelope 未換就誤判已還原。讀回的 source envelope 僅供版本比較，不可直接編輯。

資產根輸入固定，結構診斷共用 RunSubtree；群組 scope 為資產及其 Token 原有焦點 Id。Slot default 命令依 DefaultEditType，而非求值 ResultType。呼叫端仍須設計引用者驗證失效、磁碟與視窗衝突策略；這個轉接不提供跨資產原子提交。

複製完整資產至不同身分時，呼叫端可在隔離副本上以 `GraphNodeGroup.SetScope` 調整畫布歸屬。此方法只接受非空白 scope，保留群組 Id、成員、分頁與外觀，不自行保存或管理 Undo；新 scope 的合法性與整份文件的交易由呼叫端負責。不可用它直接改 Owner 正本。

### 無視窗建圖的樣式依賴

公開文件查詢與批次測試可以在 Inspector／OnGUI 尚未初始化時建立圖。註解高度量測使用 EditorGUIUtility.GetBuiltinSkin(EditorSkin.Inspector).textArea，不依賴 EditorStyles 的靜態初始化；不能要求 Agent 先開視窗，也不能把樣式例外造成的空圖當成合法結果。2026-10-30 獨立套件安裝測試涵蓋帶註解的 Property 替換、Root 移除與回復。

### 多文件資產交易與 metadata 接入

HGDocumentSession.TryOpenPreservingOwner 可接收既有 HGEditorExtensionContext，保持 Owner 不清理並沿用 root／metadata／diagnostics。HGFieldDescriptor.Create 的 managedReference（預設 false）由使用端明確宣告欄位或清單元素的持久化語意，不從目前實例猜測。

CommitAssetsPreservingOwners 對 1..16 個不同持久文件先核對全部 guard、複製並撤銷驗證狀態，再暫存全部 Owner、驗證 staged references，最後保存選定檔案。32 MiB／檔、備份合計 128 MiB；錯誤逐項回復磁碟與記憶體並驗證，結果回報 recovery directory。所有寫入後的 session 均須重新開啟。Library/GraphKitAssetRecovery 保存路徑／狀態與原始檔案備份；此機制不保證程序崩潰跨檔原子性。相依閉包與用途權限由呼叫端規劃，GraphKit 不反向引用 MCP。

## 唯讀流程描述與投影

`RoundRobin` 描述依序輪替的無條件 Case sections（至少一個、無 Inputs）；每次呼叫只執行目前 section，成功後推進並循環。使用端持有進度與取消語意，GraphKit 僅投影結構，不保存或執行進度。

`Runtime/Contracts/GraphFlow.cs` 的 `IGraphFlowContainer.DescribeFlow()` 宣告 Sequence、Conditional、Loop、FirstMatch，不排程、不求值、不取代原序列化欄位。描述借用實際 Slot／子動作清單；讀取不得建立 Slot、補 Id、修改文件或執行使用端。Conditional 的唯一 Input 是條件，兩個 section 依序為 WhenTrue／WhenFalse；Loop 的 Inputs 描述迴圈來源、Body 為每次迭代的有序動作；FirstMatch 的 Case 依判斷順序附 Condition，最後一個 Default 無條件。使用端負責確保宣告與實際執行相符，不用反射欄位順序猜語意。

`HGEditorExtensionContext` 的可選 `flowMetadata` 實作 `IHGFlowMetadataProvider`，成功回傳時完整取代內容自己的流程宣告；回傳 false 才回退 `IGraphFlowContainer`，再回退既有 `ISequentialActionContainer`。例外或無效宣告回報 issue，不改採其他描述來掩飾錯誤。未知內容保留 opaque Node，不推斷子流程；不進入引用資產、Formula、Token 或 Property 求值。

`HGFlowSnapshot.Capture(document, context)` 及 `HGDocumentSession.CaptureFlow()` 透過原 root adapter 讀取，輸出無 live Slot／Node／清單引用的唯讀 DTO。Root 與 Step 的 Path 是當次結構的使用位置，結構變更、Undo／Redo 後須重取，不是永久 ID 或可寫 handle。NodeId 只讀現有值、不補值；同一載體依使用位置展開，ReferenceCount 僅計本次投影中的 action 使用位置，不是全文件反向引用數。Disabled 包含祖先、Slot 及載體停用。未知結構以 Unknown 呈現，不代表執行或驗證失敗。

投影使用 reference identity 防遞迴，有步驟／root／section／input 數量及深度上限；循環、空 Slot、無效宣告、讀取例外與超限列入 Issues。Complete 只表示沒有擷取問題，不表示圖合法、所有 opaque 內容已理解或玩法已驗收。契約 getter 與 provider 是受信任的 Editor 接入；投影本身沒有寫入命令，不能隔離違約 getter 的副作用。Session 讀取不更動 generation、Dirty、Undo、驗證或保存。

投影 Input 另帶無連線時的純值文字摘要，Step 以 HasCustomLabel 區分作者標籤與型別名稱；只讀 DefaultObject，不呼叫 Evaluate。複合預設值不展開成可修改物件。LogicGraph 與專案在其範圍宣告流程，GraphKit 不引用使用端。

## 原畫布的巢狀 Node 與動作清單

外部連線 Node 拖回已引用它的原清單時，只切換為組合模式，沿用原 Slot、順序與設定，不新增項目；其他 Slot 仍有讀取引用時拒絕內放。

Empty Node 可拖入相容的單值 Slot，沿用 Port 的預定族、唯讀與循環檢查及內放引用守衛；尚未選擇具體型別仍屬編輯中狀態，不豁免文件驗證。

HaruGraphWindow 只有原 Node 畫布的編輯流程，直接啟用 HGGraph.Build 的 nestSlots。一般單值 Slot、可寫動作清單元素及帶 Slot 設定的輸入，沿用同一份 Slot→Node、DrawNode／DrawRows、Port、來源選單與交易。唯讀流程描述是 MCP／工具的語意查詢，不是另一個視窗編輯系統。

HGGraph.Nested.cs 按文件的實際 Slot 引用建立 view 父子森林。組合模式且全域單一使用的 Inline／Token／Asset／Property 來源可嵌入；連線模式固定保留在畫布，允許多個 Slot 使用。循環、跨群組及超過 16 層仍受既有安全限制。父子須在同一 Group／Tab 或皆未分組，不改動既有群組成員。動作清單預設展開，但尊重手動收合；不可寫清單與欄位不提供插入。欄位巢狀不代表自動推斷執行語意，未知 Action 的資料仍可用原 Node 檢視。

量測由葉往根計算寬高，定位及繪製由根往葉，Header／Slot 設定／嵌入內容分開量測。NestedParent／NestedSlot／SocketContentY 只存在 view，不能回填投影位置；拖父節點帶整個子樹，層級提昇操作以最外層為區塊。內部 Slot 邊不畫也不命中，資料端點仍存在。普通欄位、Slot 設定、清單把手／刪除仍用原生控制項。

單選拖 Node Header 到單值槽以 HGPortConnection.Check 判斷族、唯讀與循環；同槽、無效目標、父框內放空、畫布外及 Esc 取消。抽出到畫布會斷開原引用並保留原空槽，來源留在候選池，槽位設定不被丟棄。已共用的外部來源拖入只新增引用。清單項目要移到插入線，避免將整個 Slot 設定誤當成單一連線覆寫。

清單底部的新增按鈕直接新增 Default／空 Slot 項目，不顯示來源選單。拖到清單標題、元素上緣或尾端會顯示插入線；清單間移動搬原 Slot，保留 Id／Label／Disabled，沿用 HGFlowStructure.ResolveTransfer 的型別、範圍及自我子流程守衛。從外部來源加入則建立新 Slot；來自單值動作槽時保留其 Label／Disabled 並留下原空槽。多選維持原畫布搬移，不做多項拼裝。

TryMutateContent／ApplyGraphMutation／AttachSource 共用草稿、失敗回復與 Undo；中間 TrackChanges 暫停，最後一次 Invalidate。WindowSession 的流程結構／值／來源命令維持可用，MCP 經 HGDocumentSession 使用同一份圖資料及共用結構守衛。公開背景 API 不依賴 MCP／JSON。

HGDocumentSession.Geometry 使用相同巢狀量測；nodes 的 parent_node_id 表示 view 包含關係。所有祖先／子孫的預期接合區不計為重疊，內部槽邊不列示意線路。HGGraphSnapshotSafety 共用隔離及原生值檢查，不負責呈現另一套 UI。背景 SVG 仍不是 IMGUI 截圖。

跨使用端與人工驗收見 [HybridFlowValidation.md](HybridFlowValidation.md)。Unity 編譯、測試、拖放及畫面由使用者驗證。

> Trace: verified 2026-10-31 · doc `Doc/2026-10-2/REPORT_GraphKit多層巢狀與流程介面整併.md`（來源靜態核對；Unity／拖放／視覺待驗證）

已填入巢狀 Node 的簡單 Slot 使用左 Label／右 Node，Node 標題只顯示自己的名稱；已有內容時不另畫 Slot 外框。含額外 Slot 設定者在左側保留展開箭頭，設定內容排在 Node 下方。Default／外部引用維持單列參數。

動作清單收合保留 NestedParent／NestedSlot 歸屬。被收合列持有的唯一內放 Node 及其內放後代一併隱藏，展開後回原內容欄；Window 的可達性走訪不穿過隱藏的內放列。共用外部來源仍依既有引用可達性判定，不因收合一處而被全域隱藏。

左右內放配置：父 Node 本體與 Header 維持自身宣告寬度，高度依子樹量測。單值槽與 NodeList 各自繪製 Slot 框，向右延伸只包住直屬子 Node 本體，不追隨更深層的 Slot 延伸；子 Node 留在左標籤右側的內容欄，維持自身寬度與完整圓角外框，不移到父層右緣。父層右框在 Slot 延伸區留出開口。可見範圍、命中、拖放與自動排版計入 Slot 延伸範圍。清單把手維持固定欄位和垂直置中，收合狀態保存。投影不回填儲存座標。

> Trace: verified 2026-11-01 · doc `Doc/2026-10-2/REPORT_GraphKit固定寬度與開口接合.md`（使用者視覺回報後恢復內放；來源靜態核對，Unity 待驗證）

槽位內容使用同一區域：未接來源顯示常數與原 Port，點空 Port 依原 Slot 候選契約建立 Node，拖入及拉線共用原連線守衛；已有來源顯示 Node／引用名稱，不編輯備援常數。NodeSocket 不配置額外空框高度與型別 chip，型別仍由 Slot／Port 契約判定。Slot 有 NestedNode 才隱藏輸入 Port；未接來源與外部接線均保留原 Port。內放 Node（NestedParent 非空）隱藏 Header 輸出 Port 與命中，不預留標題接點空間；外部 Node 保留輸出 Port。內放清單項目不顯示 ×，保留排序把手；Node 的來源 ▾ 提供拔出、移除與公式項目的改為常數，無需右鍵。邏輯端點保留以供拖入型別／循環守衛，不以畫布裝飾的顯示決定來源相容性。來源相容性與拖入守衛仍沿用原 Slot／Port 契約。常數儲存不因接線或拔除而清除；求值失敗政策由各使用端決定。

> Trace: verified 2026-10-31 · doc `Doc/2026-10-2/REPORT_GraphKit槽位內容合併與求值default.md`（來源及資產文字盤點；Unity 待驗證）


### 參數與清單控制欄對齊

有名稱的 NodeList 標題獨佔上方一列，項目與新增按鈕排在下面，項目保留 ListGutter 把手欄；收合只顯示標題。隱藏名稱的清單保留原精簡配置。內放單值 Slot Label 依欄位排列設定呈現。普通參數與 Slot 的預設值欄起點由 HGGraph.ParameterColumnLeft 決定，普通群組／Slot 設定的縮排只影響 Label。明確宣告的 Label 寬度仍沿用既有規則，無 Label 的值維持自身縮排。

普通值與可內放 Slot 的右側共用 ParameterRightInset（PortDiameter + 10px），未放 Port 的列也保留該空間。ValueFieldRect 同時供 drawer 量測與繪製，避免 enum／自訂控制項與 Slot 各算一套寬度。需要顯示型別 chip、清單刪除等控制項的列仍額外保留其必要寬度；Spinner 的完整列介面維持原版面。

> Trace: verified 2026-10-31 · doc `Doc/2026-10-2/REPORT_GraphKit清單拖放與常數入口.md`（來源靜態核對；Unity 視覺待確認）

### 清單拖放與常數

Canvas 的清單新增入口是展開清單底部的整列按鈕，標題旁不放 ＋。可寫 List<ActionSlot> 與 List<FormulaSlot> 標記 NodeList，共用左右兩欄量測與拖放插入；各類清單的新增按鈕一律直接新增預設元素：公式 Slot 為 Default，動作 Slot 為空槽，不跳選單；要使用 Node 可拖入該槽或清單插入位置。List<int>／List<string> 等純值清單仍只有常數新增，不將 Node 寫進純值元素。固定長度或唯讀清單不得改結構。

拖入插入位置新增 Slot；跨清單搬移原 Slot，保留常數與設定，相同清單重排修正移除後索引。動作沿用 HGFlowStructure.ResolveTransfer，所有 Node 清單保留族、循環與唯讀守衛。內放清單 Node 拖到畫布空白處時移除原項目，來源留在畫布／候選池；畫布外、其他 Node 的非接收區及 Esc 取消。外部共用 Node 的搬動不移除引用項目。

Node 來源 ▾ 的「改為常數」僅斷開公式清單項目的來源，保留原項目與儲存 Default；來源留在候選池。▾ 同時提供移除此項目；將 Node 移出槽位直接拖到畫布空白處，不提供拔出選單。新增與搬移沿用既有交易、回復與 Undo，不改序列化型別或資產。

> Trace: verified 2026-10-31 · doc `Doc/2026-10-2/REPORT_GraphKit清單拖放與常數入口.md`（來源靜態核對；Unity 編譯／拖放／Undo 待驗證）

### Node Header 收合

Header 左側 ▾／▸ 收合整顆 Node，保留展開寬度，只占 Header 高度；內放後代隱藏但保留歸屬。外部接線集中到最外層收合 Node 的 Header 右側，集中端點只供顯示，不暴露隱藏欄位操作；展開後回原欄位。狀態沿用 GraphViewState.Folded／Unfolded，保留 key `nodeId#@node`，走 SetListFolded／MarkViewStateChanged，屬版面修改而非執行內容。無 ViewState 持有者時只存於視窗查詢表。RevealNode 同時展開內放祖先。原 Header 狀態提示維持可見。

> Trace: verified 2026-10-31 · doc `Doc/2026-10-2/REPORT_GraphKit節點Header收合.md`（來源靜態核對；Unity／接線／保存與 Undo 待驗證）

## Optional AI/MCP access


可選工具、安裝及獨立套件邊界見 [MCP 維護手冊](Mcp/Maintenance.md)。流程契約／快照、MCP 結構操作、背景幾何、草稿保護及保存守衛保持可用；與人工 Node 編輯使用同一份原始圖資料。

清單不顯示 1.／2. 序號，順序由上下排列表示；ListGutter 為 16px，只保留排序把手與其命中區。

HGHideLabel 的內放 Slot 不預留名稱欄，但在 Slot 框左側保留 12px 層級縮排；單值另保留必要設定箭頭。NodeList 隱藏名稱與數量，僅預留 12px 收合箭頭欄及固定 ListGutter 把手欄；項目沿用清單內容起點，不移動把手相對位置。

Timing HEAD 的根動作清單依文件 ItemsOf 回傳的清單身分辨識，隱藏 Actions 名稱、數量及清單收合箭頭；只留固定排序把手欄與底部新增按鈕，不加 12px 層級縮排（`HGGraph.NestedLabelWidth`）。整組沿用 Header 收合，舊清單收合狀態不再遮住內容；其他分支清單維持原規則。TimingActions 僅為 view 旗標，不修改文件或保存格式。

清單新增入口統一放在展開清單底部的整列按鈕（動作清單為「＋ 新增動作」，其他為「＋ 新增項目」），標題旁不放 ＋。可編輯清單量測預留一列，Slot 框涵蓋此列；空清單也可直接新增 Default／空 Slot。收合時隱藏底部按鈕，唯讀與固定長度清單不提供新增。Timing 仍無清單收合箭頭，保留 Header 收合與排序把手。

底部新增按鈕使用獨立實心底色、ListRule 淡邊框與 3px 圓角，hover 時提亮；沿用主題 NodeBody 作實心灰底色來源，不變更排序把手共用的 ListAdd 樣式。

底部新增列高度為 RowHeight + 8px，按鈕維持 RowHeight，上下各留 4px、左右在內容區再收 4px。背景由 NodeBody 小幅提亮且 alpha 固定為 1；文字採獨立 ListFooter 樣式使用 Text 色，其他 ListAdd 控制項維持原樣。

## HGLabel 三種排列

複合 class 清單元素使用可獨立收合的 Foldout 列，預設展開；成員沿用 FoldoutOwnerRow、CollapseRows 與既有版面保存，不改動資料。標題列保留排序把手與刪除按鈕；收合摘要只讀首個非動作 Slot 的內放來源名稱與動作清單項數，沿用 Elide／Tooltip。元素內部清單可獨立收合。

複合 class 清單元素內的 Slot 框左緣，依該列 LeftPad 與 Depth 縮排至 class 內容區；不沿用父 Node 的最左緣。SlotBounds 同時提供繪製與命中範圍，右緣及 Node 內容位置維持既有計算。

`HGLabel.Layout` 使用 `HGLabelLayout.Horizontal`（預設）、`Vertical`、`Hidden`。Horizontal 為左 Label／右 Slot；Vertical 在單值 Slot 有內放 Node 時預留一列標題、Node 排在下面，未內放（常數、外部接線、共用引用）仍用左右排列。有名稱的 NodeList 一律標題在上、項目在下，保留排序把手及底部新增按鈕，不依 Horizontal／Vertical 切換。一般值不因 Vertical 改成兩列。

Hidden 只隱藏 Label，不隱藏 Slot；沿用 12px 層級縮排。既有 HGHideLabel 相容為 Hidden，與 HGLabel 同時標記時隱藏優先。不要改動既有資產。descriptor factories 提供尾端可選 `labelLayout:`，原 `hideLabel: true` 同樣優先。新增欄位使用 `[HGLabel("條件", Layout = HGLabelLayout.Vertical)]` 或 `[HGLabel(Layout = HGLabelLayout.Hidden)]`。

> Trace: verified 2026-11-01 · doc `Doc/2026-11-0/REPORT_GraphKit_Label排列整合.md`（來源靜態核對；Unity 編譯與測試待執行）

Vertical 單值 Slot 使用 ListGutter（16px）前置欄。具名 NodeList 的項目保留同層水平單值 Slot 的名稱欄寬，與條件等單值內容對齊；把手位於項目左側。清單底部新增按鈕與該清單直屬 Node 的最大本體寬度一致，空清單使用父 Node 寬度。複合清單與 Slot 外框只包本層直接引用的 Node 本體，不沿用 NestedVisualWidth 追隨孫層延伸；完整子樹寬度仍用於畫布裁切與排版。

Token、Asset、Property 引用 Node 與 Inline Node 共用內放投影與外觀，不縮成另外的卡片。唯一 Slot 引用的載體可內放，隱藏 Header 輸出 Port 與內部線，保持現有來源欄位與引用資料；Property 拖入仍走原 Port 相容性守衛。共用同一 GraphNode 載體、跨 Group／Tab、循環與超深者維持外部連線。不同載體引用同一 Token／Asset／Property 定義可各自內放，不複製來源內容。Property 寫入端與 PropertySlot 保持既有接線契約。

同一父 Node 的 Slot 框共用所有可見直屬子 Node 的最右緣（不追溯孫層）；空／收合分支亦沿用此右緣。新增按鈕左緣對齊清單內容起點，右緣距 Slot 框 NestedPadding，不重複累加內距；上下各 4px 維持不變。

單值內放 Slot 的延伸框高度只包含 Label 與子 Node（SocketContentY + 子 Node.Height + 上下 NestedPadding），不包含下方 SlotSettingsRow。完整列量測仍保留設定列高度；設定沿用父 Node 寬度，在延伸框外下方繪製。框線開口與延伸區命中使用相同 SlotBounds。

一般參數、Slot Label 與清單標題統一預留 14px 箭頭欄；Slot 設定展開箭頭使用此欄，無箭頭時留白，不改變值／內放 Node 起點。Hidden 不增加可見 Label 留白，清單標題由自身箭頭欄處理避免重複縮排。

## OutputProperty 與讀取 Node 分離

PropertySlotBase 欄位直接顯示相容 Property 選單及「不輸出」，不提供畫布寫入 Port／連線／殘影；PropertyNode 只顯示讀取輸出。僅寫入關係不使目標 Node 在畫布可見，也不計入內放讀取來源的共用計數。PropertySlot.Node 保存結構沿用；舊寫入 Port adapter、接收端與連線操作已移除，既有資產不遷移；寫入仍在動作執行時發生。

選擇目標沿用內容交易及 Undo，限制當前庫與同族。換目標建立獨立引用載體，不改寫其他讀取者共用的舊載體；清除只清此 Slot，不刪 Property 定義。選單 generation 過期時拒絕寫入。

OutputProperty 使用獨立繪製列：淡紫色底帶、紫色左側細線，Label 保留原名、不加文字前綴，選單可選相容 Property 或不輸出；型別 chip 保留，不預留舊 Port。PropertySlot 不登記 Input／Output Port；背景幾何、Link resolver、拖線建立、斷線與工具接點皆無寫入特殊路徑。

GraphNode 的舊 Property 輸入欄位、API 與型別均已移除。2026-11-01 已依使用者授權用 Unity 重存剩餘 8 個資產，Assets 序列化舊記錄清零；不保留反序列化空型別或一次性工具。

OutputProperty 選單與型別 Chip 共用 4px 右側預留，兩者以 SlotChipGap 分隔，Chip 不再沿用輸入 Port 的位置。PropertyNode 本體只有一列來源選擇，不繪製舊寫入文字列或預留其高度。

## 每 Slot 獨立 Property 引用

Property 定義共用；預設組合模式的引用載體按 Slot 獨立，明確選連線模式則允許共用同一載體。新接線／Slot 拖入／清單追加及將共用載體改成 Property 時，若另一個 Slot 已使用相同 Property 載體，就建立新的引用載體；不複製 GraphProperty、Slot 初始內容或執行期值。Inline／Token／Asset 的共用規則不變。

現有資產的一對多已依使用者明確授權於 2026-11-01 透過 Unity 直接拆分並存檔（10 個資產、40 個引用），不提供一次性工具列按鈕，也不在載入、建圖或保存時隱式轉換。第一個 Slot 保留原載體，其他 Slot 改用新 ID 載體，保留來源定義、Note、Disabled、已設座標。Union 包裝與實際選定 Slot 視為同一個使用位置。共用拆分 helper 留供來源切換的正常操作使用。

> Trace: verified 2026-11-01 · doc `Doc/2026-11-0/REPORT_Property每Slot獨立引用.md`（來源靜態核對；Unity 操作／保存／測試待執行）

巢狀引用計數同時納入文件的實際 Slot 與目前畫布的 InputSlot，按 Slot 身分去重（Union 使用 SelectedSlot），不把同一使用位置計兩次。Asset／Token 焦點的獨立工作副本即使不在 model.Data 仍可內放；文件內其他真正使用者仍計入，維持共用來源的外部連線。

> Trace: verified 2026-11-01 · doc `Doc/2026-11-0/REPORT_AssetToken焦點內放計數修正.md`（Unity 建圖與 20 個巢狀測試通過）

## 每 Node 的組合／連線設定

GraphNode.Mode 保存 GraphNodeMode.Composition（0，預設）或 Connection（1），不是整張圖的切換，也不是依引用數暫時計算的顯示旗標。拖 Node 到 Slot／清單設為組合，拉 Port 線設為連線，不提供模式選單；走既有內容交易、Undo 與保存。更換來源內容不重設 Mode。

組合模式在可內放的唯一 Slot 中展開；拖入組合時拒絕其他讀取使用者；Port 拉線則在同一交易自動改成連線模式。連線模式即使只剩一個使用者也維持外部 Node 與 Port，一對多保留同一載體。PropertySlot 寫入目標不算讀取使用者，Union 包裝不重複計數。Inline／Token／Asset／Property 共用同一規則。

組合改連線（含拔出／拖到空白畫布）保留原 Slot 與清單項目，不解除引用；只改 Mode 與畫布座標。拖入 Slot／清單切成組合前檢查其他讀取使用者；連線改組合多於一個使用者時拒絕，不自動複製或斷線。零使用者的組合 Node 可暫留候選池，等待拖入 Slot。

既有資產中的共用 Node 已依本輪授權由 Unity 明確保存為 Connection：AssetPipeline 4 顆、GluttonousSalamander 5 顆。只改模式，沒有改定義、引用、數值或 ID；不保留轉換腳本／按鈕，也不在載入時增加歷史分支。

> Trace: verified 2026-11-01 · doc `Doc/2026-11-0/REPORT_Node組合與連線模式.md`（來源與 Unity 資產核對，測試結果見報告）

### 槽位拖曳提示

內放 Node 拖曳時，Label 與清單把手的垂直位置從父 Node＋SocketContentY＋NestedPadding 計算，不使用移動中的子 Node.Pos。Slot 框和排版高度保留，原位畫淡色佔位框。單一 Slot 接受落點只以淡青底色與外框呈現，範圍使用實際 ScreenRect，不依拖入 Node 尺寸延伸、不畫卡片預覽、不重建排版或修改來源；無效落點顯示錯誤框。清單新增仍用插入線。預覽在節點繪製後以 Repaint overlay 畫出，不建立互動控制項。

### 巢狀節點選取提示

一般編輯模式的選取、搜尋命中及拉線候選以標題框與左側線強調；本體框與 Root 光暈在欄位內容之前繪製，避免父層右緣覆蓋延伸的清單／Slot。低倍率總覽維持完整輪廓。新增項目／動作按鈕的繪製與點擊範圍限制在所屬 Node 本體內，不使用延伸清單面板或子 Node 寬度；垂直量測與插入落點維持既有規則。

> Trace: verified 2026-11-03 · doc `Doc/2026-11-0/DECISION_GraphKit巢狀選取提示.md`（靜態核對；Unity 視覺待驗證）
