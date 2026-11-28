# MinasisUI 1.0.17 APIガイド

設定ウィンドウと一覧＋詳細画面は MinasisUI.Workspace を入口にする。基本入力は WorkspaceUi.Controls、操作ボタンと二択スイッチは WorkspaceUi.Flow、画面の区切りは WorkspaceUi.Card / Columns を使う。SCF側の通常ボタン・選択行・プルダウン候補行・チェック・トグル・ラジオ・文字／数値入力・スライダー・二択スイッチは同じ基本入力実装を呼ぶ。

表示言語は画面ごとに `WorkspaceUi.UseEnglish` で指定する。`Controls.LanguageSelector(ref selected)` は 0 が English、1 が日本語。選択の保存と各プラグインの翻訳は利用側が行う。メニューやタブの表示名は `WorkspaceUi.UpdateLabels(definition)` で更新する。ワークスペース、ページ、タブのIDと順序を保持する。

## 導入

利用側のvendorなどへ採用版のMinasisUI.dllとLICENSEをコピーし、ADOPTION.jsonの版とSHA256を照合して固定する。利用側のプロジェクトからDLLを参照し、利用側も再ビルドする。0.1系から0.2系への更新はコンストラクターの公開シグネチャが変わるため、既存バイナリへDLLだけを差し替える運用はできない。

~~~xml
<ItemGroup>
  <Reference Include="MinasisUI">
    <HintPath>vendor/MinasisUI/1.0.4/MinasisUI.dll</HintPath>
    <Private>true</Private>
  </Reference>
</ItemGroup>
~~~

ビルド出力にMinasisUI.dllを含める。DalamudやImGuiはホストの参照を使う。キットの見本では同じソースを検証するためProjectReferenceを使っている。

## 設定ウィンドウ

初期化時にWorkspaceUi、WorkspaceWindow、WorkspaceFontsを所有し、WindowSystemへ登録する。以下のuiとwindowは描画ごとに作り直さず、プラグインのフィールドに保持する。

~~~csharp
var ui = new WorkspaceUi(new("my-plugin.settings", "My Plugin", "My Plugin", "1.0",
[
    new("general", "基本", FontAwesomeIcon.Cog, []),
]), preferences: configuration.UiPreferences);
var window = new WorkspaceWindow(ui, DrawContent);
var fonts = new WorkspaceFonts(pluginInterface);
WorkspaceUi[] surfaces = [ui];
windowSystem.AddWindow(window);

void DrawContent() => ui.PageScrollPane("settings", () =>
{
    ui.Card("general", "基本設定", 160, () =>
    {
        if (ui.Controls.Checkbox("enabled", "有効にする", ref enabled))
            SavePluginSettings();
    });
});
void Draw() => fonts.Draw(surfaces, windowSystem.Draw);
~~~

WindowSystemのDraw、開閉、イベントの登録解除は利用側で扱う。プラグイン終了時は描画イベントを解除し、WindowSystemから取り除き、ui.Dispose()、fonts.Dispose()の順に解放する。未保存UI状態の保存処理はui.Dispose()時にも呼ばれるため、保存ハンドラーはその後で解除する。

最小サイズは共通で450×600。個別指定のminimumSize引数は0.2.0で廃止した。ページ内タブは空配列で省略できる。再オープンは最初のページ・タブに戻り、タイトルバーの最小化だけなら選択を保持する。

## UI状態の保存

ファイルの読込・書込と実際の保存成功の判定は利用側が担当する。

~~~csharp
ui.Persistence.SaveRequested += request =>
{
    configuration.UiPreferences = request.Preferences;
    SaveConfiguration(); // 失敗時は成功通知せず、利用側で例外やエラーを処理する
    ui.Persistence.AcknowledgeSaved(request.Revision);
};
~~~

実際のサンプルでは保存エラーを確認してから成功通知する。保存はUIスレッド上で順番に実行するか、利用側のキューで直列化する。非同期の場合も古いスナップショットが新しいものの後にファイルを上書きしないようにする。

保存対象は左ボードの手動開閉と列幅。列幅の保存要求はドラッグ終了時に発行する。画面幅による丸めは表示だけに適用し、保存した希望幅を維持する。列幅の保存キーはページID／タブID／ColumnsのIDで構成する。古い保存成功通知が届いても新しい変更は未保存として残る。失敗後はPersistence.RequestSave()で再試行できる。

左ボードをコードで切り替える場合はui.SetSidebarCollapsed(bool)を使う。幅600以下の自動折りたたみは手動値を変更しない。

## 一覧＋詳細

一覧データと一時状態は利用側が保持する。

~~~csharp
WorkspaceListState state = new() { AllowReorder = true };
WorkspaceListItem[] items =
[
    new("item-a", "項目A") { Icon = FontAwesomeIcon.Comment, Enabled = true },
    new("item-b", "項目B"),
];
~~~

Ui.Columnsの中央側でSearchableListを呼び、右側でstate.SelectedIdのデータを描く。ビルド可能な全体例はexamples/IntegrationSample/WorkspaceExample.csにある。

~~~csharp
ui.Columns("items", 184, 1200, () =>
{
    var result = ui.SearchableList("items", items, state);
    if (result.Move is { } move)
        ApplyMoveAndSave(move.SourceId, move.TargetId, move.AfterTarget);
}, DrawSelectedDetails);
~~~

- IDはフォルダーを含め一覧内で一意。位置や表示名をIDにしない。
- 選択IDは検索や並べ替え後も保持し、削除されたら解除する。
- SelectFirstOnSearchを有効にした一覧は検索変更時に先頭結果を選ぶ。
- ScrollSelectedIntoViewをtrueにすると一度だけ対象を表示範囲へ寄せ、必要な祖先フォルダーを展開する。フィルターに隠れた対象へ繰り返し移動しない。
- Childrenを指定した行はフォルダー。CollapsedFoldersは一時状態として利用側が保持できる。
- 検索中と階層一覧では並べ替えを停止する。ドロップ成立時だけ安定IDと挿入方向を返す。データの順序を変えてから、元の選択IDで詳細を描く。
- Enabledは任意のチェック欄。ToggledIdとEnabledを受け取って利用側のデータに反映する。
- IconとTextureは任意。テクスチャの所有権と破棄は利用側。
- 元のインデックス型SearchableListと辞書引数付きColumnsは旧呼び出し向けに保持する。新規画面はこのガイドの安定ID型とPersistenceを使う。辞書型Columnsは互換のためドラッグ中に変更を返す。

## 任意の右クリックメニュー

SearchableListのmenu引数へ、対象IDから項目を返す関数を渡す。WorkspaceMenuItemにはアイコン・有効状態・区切り・チェック・子項目・Destructiveを指定できる。戻り値のMenuActionとMenuTargetIdで利用側の処理を実行する。メニューはワークスペースの最後に描画し、実行要求を次の描画フレームで一度だけ返す。ページ切替や最小化でもネイティブのポップアップを閉じる。

階層はクリックで直下へ展開する。通常の操作は適用時に閉じ、チェック項目の閉じ方は呼び出し側がCloseOnCheckで指定できる。特定製品でのチェック後の動作は、その利用先の設計で決める。削除／Defaultに戻す項目はDestructive=trueとし、Shift＋Ctrlの間だけ有効にする。

共通ワークスペース内の独自の行にはui.ContextMenu(id, targetId, entries, open: rightClicked)を使える。引数openは右クリックが発生したフレームだけtrueにする。ui.Toolbar(id, draw)で任意の操作群をまとめられる。

## 基本部品と単独利用

`ui.SteppedSlider("divisions", "分割数", ref value, min: 4, max: 32, step: 4)` は、最小値から一定間隔の候補だけを選べるスライダーです。数値欄に直接入力した値も最も近い候補に揃います。

Ui.Controlsが提供する文字・数値入力、スライダー、ラジオ、検索付きプルダウン、色入力、InputCommandsを使う。InputCommandsは本文を利用側、編集状態をCommandInputState、行ごとのエラーをCommandLineErrorで渡す。行数・バイト数・本文の妥当性は利用側で検証する。

通常の入力幅は内容の約半分、コマンド欄はカード内の利用可能幅いっぱいに配置する。狭いペインでは180論理pxを可読幅の目安とし、使用可能幅の範囲内で広げる。数値入力は本文と独立した±を収める幅を確保する。ラジオは行頭で一字下げ、選択マークは控えめに描画する。InputInt / InputFloatは刻み幅と範囲を指定でき、±は独立した正方形ボタン。

個別値を既定値へ戻す操作はControls.ResetValueButtonまたはFlow.ResetValueButtonで、修飾キー不要。従来のFlow.UndoButtonは同じ操作の互換名として保持する。カード全体のリセットはCardのresetコールバックを指定すると下部に置かれ、Shift＋Ctrlクリックで実行される。

ワークスペース外で使う場合はMinasisUI.Uiを一つ保持し、PushTheme()、UiHeadingFonts、利用側のImGuiウィンドウを組み合わせる。最小例はexamples/IntegrationSample/SampleWindow.cs。部品自身はホスト所有フォントを破棄しない。

## ビルドと見本

scripts/Build.ps1でライブラリ、Demo、IntegrationSample、自動チェック、オフラインプレビュー用ツールをReleaseビルドする。通常はZIPを作らない。-RenderPreviewsで画像を生成し、-Packageを明示した場合に配布ZIPを作る。

Demoは/minasisuiで共通ワークスペース、/minasisui partsで従来の全部品見本を開く。共通ワークスペースの「すべての部品を見る」からも開ける。通常の利用側にDemo・IntegrationSample・Previewを同梱する必要はない。

DLL参照の固定版にはartifacts/library-1.0.4内のDLL・LICENSE・ADOPTION.jsonを使う。ゲーム内IME・実際のDalamudアイコン・異なる採用版の同時ロードは対象環境で確認する。


## 0.2.1の共通フォームとフィードバック

Field(id, label, input, UiFieldOptions)で、入力・単位・説明・エラー・無効理由・個別リセットをまとめられる。設定値の妥当性判定は利用側で行い、Errorへ表示する理由を渡す。

~~~csharp
ui.Controls.Field("size", "アイコン", () =>
    ui.Controls.InputFloat("value", "", ref size, 1, min: 16, max: 96),
    new() { Unit = "px", Help = "表示するアイコンの大きさ", Reset = () => size = 32 });

ui.Controls.Field("color", "", () =>
    ui.Controls.Checkbox("value", "条件に応じて色を変える", ref highlight),
    new() { Enabled = !iconOnly, DisabledReason = "アイコンのみ表示中は文字色を変更できません" });
~~~

入力幅は利用可能幅に収め、単位の領域を確保する。個別リセットは横に収まらない場合に次行へ配置する。入力範囲を指定したInputInt / InputFloatは、範囲外入力を補正した理由を表示し、再編集や値の変更で古い説明を取り除く。

RadioGroup(id, label, ref selected, choices, enabled, disabledReason)で少数の排他的選択をまとめられる。候補値は配列内の位置番号。独立したON/OFFにはCheckbox、候補が多い場合はDropdownを使う。

SearchInputには入力後のクリアボタンを追加。検索語がある空結果にも解除ボタンが出る。選択保持により詳細対象が検索結果外になった場合、WorkspaceUi.SelectionContext(state, label)でその状態を表示できる。

WorkspaceListState.MaximumLabelLinesは既定2、0で行数制限を解除する。省略時は名前の前後を残し、ホバーで全文を表示する。WorkspaceListItem.IconIsDecorative=trueのアイコンは狭い行で省略し、Textureや意味のあるアイコンを優先する。

WorkspaceListState.ShowMoveButtons=trueで、選択項目を上下に移動するマウス用ボタンを表示する。戻り値はドラッグと同じWorkspaceMove。検索中は移動を無効にし、その理由を表示する。

GuardedActionとカード全体のリセット、メニューのDestructive項目、破壊的なやり直し操作は、Shift＋Ctrlの案内をホバー時だけ表示する。ボタン下には常時表示しない。DisabledReasonで利用側の無効理由を指定できる。修飾キー説明のために確認ダイアログを追加する必要はない。

### 保存状態

保存失敗時はPersistence.ReportSaveFailure(request.Revision, message)を呼ぶ。Persistence.SavePhaseでSaved / Unsaved / Saving / Failedを区別できる。WorkspaceUi.PersistenceStatus(id)とControls.SaveStatusは失敗時だけメッセージと任意の再試行操作を描く。通常の自動保存は進捗行を挿入しない。

保存失敗を設定画面の下部に固定する場合は、ContentFooterで通知を描き、ContentFooterHeightでは通知が必要なときにControls.GetSaveFailureFooterHeightを使う。ファイルIOと状態更新は利用側が担当する。

### 実際の操作を取り消す

UiUndoHistoryは直近の操作を取り消し、やり直すための共通機構。既定の保持件数は32で、構築時に指定できる。実行済みの操作について、利用側の復元・再実行処理を渡す。

~~~csharp
history.Record("貨幣の並び替え",
    () => MoveToIndex(currencyId, previousIndex),
    () => MoveToIndex(currencyId, newIndex));
ui.Controls.UndoHistory("history", history);
~~~

復元処理はデータの整合性を保つ単位で行い、必要な保存も利用側で実行する。失敗して例外が出た場合は履歴を消費しない。削除などの再実行はRecordのdestructiveRedo=trueを指定し、やり直しボタンにもShift＋Ctrl条件を適用する。利用先が変わる場合やDispose時はClear()で保持したコールバックを解放する。Spend Me Maybe Flow Previewでは追加・登録解除・並べ替えに使用している。

操作はマウスのボタンから行う。今回の改善ではキーボードナビゲーションやアプリ全体のショートカットを追加していない。文字入力とIMEは既存の入力欄の動作を使用する。


## 並べ替えのアイコン（0.2.2）

ドラッグハンドルの既定はFontAwesomeIcon.GripLines。通常は控えめな色、ホバー・ドラッグ中はアクセント色で描画する。ReorderHandleのアイコン・画像指定は引き続き利用可能。一覧の任意のクリック移動ボタンはChevronUp／ChevronDown。

## 余白と区切り（1.0.1）

UiRhythmは論理pxの共通基準を提供する。Related=4（ラベルと入力）、Item=8（項目）、Group=16（設定グループ・カード間）、Section=24（セクション）。表示倍率に追従する。Beforeは既存の大きな余白を縮めず、ペイン先頭に余白を足さない。手動配置やSameLineの途中では使わず、縦方向のまとまりの境界で使用する。

Controls.Fieldとラベル付き入力、Flow.Dropdown／FormRowはラベルを近くに配置する。本文・説明の文字サイズは維持し、説明はMuted色とする。WorkspaceUi.GroupGap／SectionGapで関係の異なる設定を区別できる。Cardは見出し下8、カード間16を確保する。Headingは自動で区切り線を追加しない。線が意味を持つ場合だけSeparator／Dividerを明示する。上部タブの線と左ボード境界は維持する。

## 設定行と一覧の密度（1.0.1）

CheckboxはControls／Flow共通の描画を使用する。四角は24論理pxの固定寸法とし、文字サイズで拡張しない。ON／OFFの外形・角丸・位置は同じ。通常の行高は最低32、次のチェック行までは最低8。ラベルは利用可能幅で折り返し、行高とクリック領域を伸ばす。一覧内ではCompactCheckboxを使用する（最低行高28、追加の行間なし）。共通WorkspaceListは自動でCompactCheckboxを使用する。

InputText／InputInt／InputFloat／Dropdown／通常Buttonは32を基準に、フォントが大きい場合は欠けない高さへ拡張する。Flowのプルダウンも同じ入力余白計算を使う。Commandは設定操作用として前後に16の最低間隔を確保し、文字とアイコンの既存整列を維持する。

Controls.SectionHeader(title, description, separator:false)は見出しと説明を一組にする。区切り線は必要な場合だけtrue。Controls.ActionRow(id, draw)は操作群の前後に16の余白を確保する。複数ボタンの横並びはdraw内でSameLineを指定できる。

Fieldは単位と32角の個別リセット領域を確保し、リセットとの間隔は8。狭い場合はリセットを改行する。WorkspaceのCardは内容幅240以上で内余白16、狭い場合12。一覧パネルの内余白は従来通り。Flow.RoundedPanelの追加オーバーロードではcontentPaddingを指定でき、既存シグネチャも維持する。

共通Demoの一般ページ「設定部品の間隔」でON／OFF、Controls／Flowのチェック行、プルダウン、主要ボタンを確認できる。設定値の保存と実際の動作は利用側の担当。

## ON／OFFの外形とウィンドウ移動（1.0.1）

チェックの四角は表示倍率だけに追従する24論理px固定。大きい文字や折り返しは行の高さで吸収する。ON／OFFは同じ塗り外形を使い、OFFは視認できる輪郭を内側に描く。レイアウト寸法だけでなく描画頂点の外形も同じにする。ドラッグハンドルの既定はGripLines。

共通WorkspaceWindowはPushChromeをBeginより前に呼び、タイトル移動の位置を描画前に適用する。ヘッダー描画途中のSetWindowPosは使用しない。直接WorkspaceUiを使う場合もPushChromeをBeginの前に呼び、利用側の初期SetNextWindowPosはその前に指定する。毎フレーム位置を強制固定する設定はドラッグを上書きするため避ける。移動はつかんだ位置からの絶対座標で計算し、閉じた・非表示・ボタン解除・別操作への移行時に追跡を解除する。低FPS自体のコマ送りを補間する処理ではない。

## 上部タブ（1.0.1）

左カテゴリ内の独立した設定群を切り替えるために使う。基本2～5個、0～1個ならタブ列なし。利用者が追加削除する貨幣・マクロ・チャットタブ等はWorkspaceListで扱い、上部タブを入れ子にしない。名称は短い内容名、よく使う設定から配置する。

WorkspacePage.Tabsに安定IDと名称を指定する。同じ列では最長ラベルを考慮した同一幅（標準144論理px以上）。狭い場合はタブ単位で順序と幅を保って次行へ折り返し、本文を下げる。タブ名の途中では改行しない。単独でも収まらない長名は共通の省略と全文ホバーを使う。選択文字と選択タブ下線はアクセント色、囲みなし、タブ領域最下部に区切り線。原則文字のみ。任意アイコンはnew WorkspaceTab("layout", "レイアウト") { Icon = FontAwesomeIcon.PaintBrush }のように指定できる。

ページ／タブ切替時は値を保持して本文を先頭に戻す。利用側は本文のスクロールにPageScrollPaneを使用する。ResetScrollOnSelectionChangeの既定値はtrue。リサイズによる折り返しでは選択IDを保持する。再オープンは先頭カテゴリ・先頭タブへ戻り、最小化だけでは選択を変えない。共通Demoの一般・レイアウト・部品／間隔の3タブで折り返しを確認できる。

## 1.0.2 管理画面用の追加API

- `WorkspaceUi.SidebarBeforeNavigation` / `SidebarAfterNavigation`: 利用側の操作を共通サイドバーに追加します。折り畳み時は非表示です。全体向けの「基本」「設定」などがあるプラグインでは、UI方式と表示言語の切替をそのページの本文に置きます。
- `SidebarRowDrawn(string pageId)`: その共通行が最後のImGui項目である間に通知します。利用側がドロップ処理を接続できます。
- `TextureRow(id,label,selected,ImTextureID?,caption?)`: 所有権を持たないテクスチャと任意のメタデータを共通行へ表示します。
- `FolderRow(id,label,selected,hasChildren,ref expanded,count=-1)`: 矢印だけが開閉、行が選択です。階層と更新処理は利用側が管理します。
- `MenuRow(id,label,FontAwesomeIcon?=null,enabled=true)`: 共通一覧行と同じ枠なしの操作項目。
- `AdaptiveColumns(id,navigationWidth,navigation,content,breakpoint=700,stackedNavigationHeight=260,stackedContentHeight=640)`: 広幅では共通Columns、狭幅ではスクロール領域内に上下配置します。寸法は論理pxです。
- `Ui.InputCommands(id,label,ref value,state,bool wrap,height=180,errors=null,enabled=true,maxLength=262144)`: 折り返しを切り替えて編集します。改行のみが論理行数に影響し、元の文字列は保持します。従来のwrap引数なしのオーバーロードも維持しています。
- `Ui.ActionPopup(id,content,minimumWidth=320)`: 最小幅付きの枠なしポップアップ。
- `Ui.ModalContent(id,title,content)`: 確認内容・操作条件は利用側で管理します。黒いoverlayは所有する最前面モーダルに限定し、描画後にホスト色を復元します。Ui.Disposeでイベントを解除します。

固定導入物は`artifacts/library-1.0.4`です。DLL・全ソースSHA256と取得元は同梱ADOPTION.jsonを正本とします。
## ゲームアイコンなどの共有テクスチャ（1.0.2）

複数フレーム再利用するWorkspaceListItemにはSharedTextureを指定する。ITextureProvider.GetFromGameIconで取得したISharedImmediateTexture自体は保持できる。SearchableListが各行の描画直前にGetWrapOrDefaultを呼び、そのフレームのHandleだけを使用する。取得不能の場合は画像なしとし、過去Handleへ戻らず、次の描画で再取得する。共有テクスチャと借用wrapを共通UIがDisposeすることはない。

new WorkspaceListItem(id, label) { SharedTexture = textures.GetFromGameIcon(new GameIconLookup(iconId)) } のように設定する。名前・所持数・項目IDと行データは従来どおりキャッシュできる。GetWrapOrDefaultの戻り値やそこから得たHandleを行データに保存してはいけない。

既存Textureプロパティは、利用側が明示的に寿命を保持するテクスチャ向けの互換入口。SharedTextureと両方指定された場合はSharedTextureを優先し、取得不能でもTextureへフォールバックしない。共有テクスチャの契約: https://github.com/goatcorp/Dalamud/blob/master/Dalamud/Interface/Textures/ISharedImmediateTexture.cs

## 安全性と表示キャッシュ（1.0.4）

SMMで確認した「変更のない計測の繰り返し」「再入」「解放途中の例外」を共通側でも点検した。長文入力は内容・幅・高さ・フォントが変わったときだけ折り返しを再構築する。スクロールバーの有無を含めて結果を保持し、フォーカス中の変化しないUTF-8本文を毎フレーム文字列化しない。本文の所有者・IME・貼り付け・ネイティブUndoの入口は従来通り。文字列とUTF-8の表示用スナップショットはCommandInputState単位で保持するため、利用側は項目削除時などに不要なstateを解放する。行番号文字列は64件、一長文の行データは現在本文のみ、一覧ラベルと高さは256件まで。

カードの内部コールバックとIDスコープは毎フレームの不要な割り当てを減らし、非表示メニューのテーマ適用を省略する。TwoOptionSwitchの前フレームまで有効なアニメーションは保持し、古い未使用IDは定期的に整理する。設定値は利用側が保持するため、アニメーションキャッシュの整理で設定値は変化しない。

UiUndoHistoryはUndo／Redoの再入を抑制する。操作コールバックがClearやRecordで履歴を変更した場合は、その変更を優先し、古い操作の後処理で新しい履歴を消さない。コールバック例外だけの場合は従来通り履歴を消費しない。

WorkspaceFonts.Drawは描画対象を一時バッファに保持し、呼出側が描画中にリストを変更しても、最初に設定した全Workspaceのフォント参照を解除する。同じWorkspaceFonts.Drawへの再入はInvalidOperationExceptionで拒否する。フォント・Workspace・IconBrowserはDispose後に描画しない。

UiResourceDisposal.DisposeAll(IEnumerable<IDisposable?>)を追加。自分が所有するリソースをすべて解放しようとし、失敗は最後にAggregateExceptionで報告する。null要素は許容。イベントの解除は利用側が担当し、ホスト所有フォント・サービスを渡さない。共通Demoの破棄処理を使用例にできる。ファイルIOやSMMの在庫・コマンド送信の仕組みを共通UIへ移す変更は行っていない。

## 1.0.5 所有ウィンドウのみの暗転
ModalContent(id,title,ownerMin,ownerMax,content)を追加。画面全体の暗転を抑え、指定矩形内かつ確認ウィンドウ外だけを暗くします。標準モーダルの前面表示・入力遮断は維持します。従来のオーバーロードは変更しません。

WorkspaceListState.CheckboxAfterHandle=trueで、行をドラッグハンドル・有効チェック・アイコン／名称の順に配置できます。チェックの値の反映は従来どおりToggledIdとEnabledを利用側で処理します。

## ホバーテキストの標準

特段の理由や個別指定がなければ、SMMの「メニューを展開」と左メニューのアイコンホバーに使う共通Tooltipを基準とする。Ui.Tooltip / Flow.Tooltipを使い、背景不透明度80％、囲みなし、内側余白は左右14・上下10論理px、倍率追従、長文折り返し。独自の外観を各プラグインで作り直さない。別の外観が必要な場合は理由を記録する。

## 1.0.11 ウィンドウの最小幅
WorkspaceWindow の第3引数 logicalMinimumWidth で、論理px単位の最小横幅を指定できます。省略時は従来の450です。

## 1.0.12 本文見出しと全幅入力
InputCommands の summaryInHeader で行数と文字数を見出し右端に置けます。InputText の fillWidth で本文欄と同じ全幅を使えます。既存オーバーロードは従来通りです。

## テクスチャ選択グリッド

`TextureChoiceGrid.Draw(ui, id, entries, selected, texture)` は ID・表示名を受け取り、クリックしたIDを返します。スクロール範囲に入ったセルだけにテクスチャを要求します。検索、選択値の保存、テクスチャの所有は利用側が管理します。画面の破棄時にグリッドをDisposeしてください。

## ワークスペースの初期表示と位置保存

`WorkspaceState.IsOpen` の既定はオフです。設定ボタンやコマンドから `Window.IsOpen = true` にします。明示的に起動時表示が必要な画面だけ `WorkspaceState { IsOpen = true }` を渡してください。利用プラグインは `WorkspaceWindow.LastDrawnPosition` で画面上の最新位置を読み取り、ホストの `Window.Position` と `PositionCondition = ImGuiCond.Appearing` で復元できます。位置の永続化は利用側で管理します。

## 上部タブの直前に固定する操作

`WorkspaceUi.TopTabsHeader` は、2個以上の上部タブを持つページでタブの前に呼び出します。対象の選択や作成など、タブを切り替えても維持する操作を置けます。戻り値が false の場合は選択対象がないなどの理由でタブ列を省略します。ヘッダーは本文のスクロールから独立し、タブ列と本文の位置はヘッダーの高さに追従します。

## 色の編集

`Ui.ColorEdit(id, label, ref rgba, enabled)` は RGBA の色見本、16進数入力、ピッカーを表示します。無効にしても値を保持し、ピッカーから不透明度も変えられます。値の永続化と適用範囲は利用側で管理します。

## 固定フッター

`WorkspaceUi.ContentFooter` に描画処理を指定すると、カテゴリやタブを切り替えても右ペイン下部に同じ操作を表示できます。`ContentFooterHeight` は利用可能な論理幅に対する高さを返します。本文はフッターの上で縦にスクロールします。`ContentEnabled` をOFFにすると本文の操作を無効にします。ナビゲーションとフッターは引き続き操作できます。

`DrawStatusFooter` は全体スイッチと `WorkspaceStatusIndicator` の一覧を描画し、スイッチが押された場合に `true` を返します。`GetStatusFooterHeight` を `ContentFooterHeight` から使用すると、アイコンの折り返しに高さが追従します。設定値の保存は利用側で行います。

♡は設定ウィンドウ本文内の支援・Discord専用ページを開きます。OFUSEとMinasis Workshopの案内は共通側で管理します。♡の再クリックまたはカテゴリ選択で設定へ戻ります。URLと文言を利用側へ複製する必要はありません。
