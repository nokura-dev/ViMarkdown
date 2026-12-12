# 変更箇所からのテスト選択

`--affected` は影響するスイートを選択し、スイート名と理由を表示して実行します。`--affected --dry-run` は選択だけを行い、GUI初期化・テスト実行・成功記録の更新をしません。

## 全件実行の優先

ユーザーが全件実行を指示した場合は `--all` を使います。成功済みでも全スイートを実行し、`--affected`・`--suite` と併用しても全件を優先します。引数なしも全件実行です。CIと配布前の検証では自動選択を使いません。

`--suite` は従来どおりカンマ区切り・繰り返し指定・大文字小文字を区別しない名前指定に対応します。`--all` のない `--affected` と `--suite` の併用は、指示が曖昧になるためエラーにします。不明なオプションやスイート名もエラーです。

## 監視と対応表

監視対象は `src/`、`tests/`、`scripts/`、`.github/`、ルートのビルド設定、D2の CLI・ライセンス定義、テスト用Markdownです。`bin/`、`obj/`、`node_modules/`、成功記録、通常の説明文・生成画像は除外します。

`TestImpactRules.cs` の対応表は直接の呼び出しだけでなく、イベント・リフレクション・共通ヘルパー経由の影響も含めます。

| 変更例 | 対象 |
|---|---|
| `DocxExport.cs`・`OfficeExport.cs`・`XlsxExport.cs` | Word／Excel出力と図面の埋め込みに関係するスイート |
| `MarkdownExport.cs`・`MarkdownExportRewriter.cs`・`ExportFileNames.cs` | Markdown・Office出力・D2・図面出力に関係するスイート |
| `WorkspaceSearch.cs` | `WorkspaceSearchChecks` |
| Vimキー解釈・入力・移動・編集・macOS入力 | 画面操作の回帰スイート一式（IME・履歴・フォーカス・検索・ショートカット等も含む） |
| 個別のテストファイル | 対象スイート。`PageInkAlignmentChecks` はそのヘルパーを使う `ModeAlignmentChecks` も対象 |
| アプリ初期化・描画共通処理・DB・プロジェクト設定・テスト共通基盤・未登録入力 | 全スイート |

ファイルの追加・削除・名前変更は、登録済みのファイルを含めて全件実行します。新しい共通ヘルパー等を対応表へ登録し忘れても、黙って除外しません。スイートが追加されて成功記録がない場合も実行対象です。

## 成功記録

スイートごとに、影響する入力のSHA-256と実行条件を記録します。OS・CPU・.NETランタイム・SDK・Debug／Release・依存パッケージ・D2実行条件が変わると、全件を再検証します。`--d2` で指定した実エンジン検証と描画オプションの対象は、明示要求として必ず選びます。

記録は `.cache/checks/state.json` へ一時ファイルから置き換えて保存します。選択した全スイートが成功し、実行前後の入力が一致するときだけ更新します。失敗した場合は、途中まで成功していても更新しません。

ファイル集合・実行条件の全件基準は、全スイートが成功したときだけ更新します。一部の手動実行で、初回や環境変更後の全件実行を省略することはありません。記録が存在しない・壊れている・形式を認識できない場合も全件実行です。

## 古いビルドの取り違え防止

テストプロジェクトのビルド成功時に `check-build-inputs.txt` を出力します。起動時に現在のソース・設定・テスト用Markdownと照合し、不一致なら実行を止めます。ソース変更後は `--no-build` を使わずビルドして実行してください。ビルド・復元に失敗した結果を成功記録に反映することはありません。

## 選択機構の検証

`AffectedChecksChecks` は初回・無変更・個別変更・間接依存・キーマップ必須回帰・共通処理・未登録入力・追加／削除／名前変更・環境変更・部分成功・失敗後の再選択・全件優先・描画／実D2指定・引数エラー・記録破損・確認時の無書き込み・古いビルド・監視対象の除外を検証します。

対応表は静的解析による完全な依存関係の証明ではありません。判断できない共通処理は広く選び、全件実行をCI・配布前・明示指示時の最終確認として維持します。

実装時の検証（2026-11-20）:

- `--all` で32スイート・2,036チェックが成功（選択機構の69チェックを含む）。
- 実コマンドで無変更時の省略、全件優先、破損記録、初回、docxだけの選択と記録更新、dry-runの無書き込み、不正指定、古いビルドの拒否を確認。
- Releaseビルド成功、警告0・エラー0。

## ダイアグラム：ステップと機能カテゴリ

ダイアグラムの操作フローは機能が分かるスイート名で登録しています。`--diagram-step 1`〜`8` と旧名の `--suite DiagramStep1Checks`〜`DiagramStep8Checks` でも同じ操作フローを選択できます。

| 旧ステップ | 現在の操作フロー |
|---|---|
| 1 | `DiagramOpenSaveChecks` |
| 2 | `DiagramMarkdownIntegrationChecks` |
| 3 | `DiagramDraftRecoveryChecks` |
| 4 | `DiagramShapeToolbarChecks` |
| 5 | `DiagramClipboardChecks` |
| 6 | `DiagramConnectorInteractionChecks` |
| 7 | `DiagramStructurePersistenceChecks` |
| 8 | `DiagramFileRoundTripChecks` |

カテゴリは `diagram-model`・`diagram-storage`・`diagram-canvas`・`diagram-rendering`・`diagram-import`・`diagram-recovery`・`diagram-editing`・`diagram-connectors`・`diagram-structures`・`diagram-assets`・`diagram-clipboard`・`diagram-export` です。カテゴリと `--suite` の選択が重なってもスイートは1回だけ実行します。

```sh
dotnet run --project tests/ViMarkdown.Checks -- --category diagram-connectors
dotnet run --project tests/ViMarkdown.Checks -- --category diagram-clipboard
dotnet run --project tests/ViMarkdown.Checks -- --suite DiagramFileRoundTripChecks
```

`TestImpactRules` は、図形モデル・パレット・ポートの変更でダイアグラム全スイートを選びます。クリップボードの画像転送処理では通常画像と図面の両方を選びます。ポインター処理や接続線描画を分割したファイルは、元のファイルと同じ影響範囲を持ちます。

テストは一時DBを使用し、復元テストでは確定保存・下書き破棄を通さずにウィンドウと接続を解放し、同じDBを再起動します。これは復元データの保持・検出・再読込の自動検証であり、OSの強制終了や停電、実機のIME・ネイティブD&D・クリップボードを網羅するものではありません。


## 現在のテストスイート一覧（54件）

### Markdown・エディタ・Vim（17件）

| スイート | 主なテスト項目 |
|---|---|
| `ProjectionChecks` | Markdown表示単位と原文位置、コードサンプル、絵文字・結合文字 |
| `LayoutChecks` | 見出し・コード・折り返しの行高、カーソル、チェックボックスの描画位置 |
| `MarkdownSyntaxChecks` | リスト・引用・リンク・タスク、表の列揃え・セル移動・3モードでのリサイズ |
| `NavigationChecks` | 引用符・リスト・リンク・コードフェンス・空行を含む表示上の移動 |
| `PageInkAlignmentChecks` | ページ・表示モード・表示倍率をまたいだ文字の描画開始位置 |
| `ModeAlignmentChecks` | 挿入・整形表示の切り替え時の行高・カーソル・スクロール位置 |
| `InsertLineEmphasisChecks` | 挿入モードの行番号・現在行の下線・折り返しへの追従 |
| `MarkdownHighlightChecks` | 原文の配色・フォント、コードフェンス編集とUndo後の色分け |
| `EditorViewChecks` | エディタ画面の構成、同梱フォント、表示切り替え時の原文保持 |
| `FocusChecks` | 一覧・検索欄・エディタへのフォーカス移動、一覧再構築後の保持 |
| `ImeChecks` | IME未確定文字の表示・候補位置・確定・取消 |
| `VimCommandChecks` | キー解釈、移動・編集・選択・置換・検索・Exコマンド |
| `MovementAuditChecks` | 書記素・行・単語移動、ビジュアル選択・矩形選択、単語検索 |
| `LineEndEditingChecks` | `d$`・`D`・`x`・`2x`の行末動作、位置・改行・削除レジスタ |
| `ParagraphNavigationChecks` | 段落移動と文頭・文末・空文書での停止 |
| `LineBreakChecks` | LF・CRLF・CR、連続空行、行頭タブ、`<br>`と原文の位置対応 |
| `ScrollChecks` | 挿入・ノーマル・ビジュアルのスクロール範囲、つまみ、カーソルの可視性 |

### ワークスペース（11件）

| スイート | 主なテスト項目 |
|---|---|
| `PaneNavigationChecks` | 期間・ノート・ページ・検索結果のキーボード移動とフォーカス |
| `TrashChecks` | 論理削除・期限切れ・復元、削除済み図面の参照復旧 |
| `WorkspaceChecks` | DB移行、自動保存、ノートとページの所属、期間・並び順の復元 |
| `WorkspaceSearchChecks` | 検索範囲、改行ごとの一致位置、結果の移動・ハイライト |
| `WorkspaceShortcutChecks` | 作成・改名・検索等のショートカット、新規ページの自動命名 |
| `WorkspaceMenuChecks` | 一覧のメニュー項目、選択や未分類に応じた有効化、各操作への接続 |
| `DetachedEditorChecks` | 別窓の編集・保存・検索、親ウィンドウとの連携、終了時の復帰 |
| `PageMoveChecks` | 単一・複数ページの移動、選択・本文・カーソル位置の保持 |
| `WindowPlacementChecks` | 位置・サイズ・最大化状態の復元、破損設定や最小サイズ |
| `WorkspacePaneChecks` | ペインの折りたたみ・幅調整、最小画面での表示、ページ行の配置 |
| `HistoryChecks` | Undo／Redoの本文・カーソル復元、履歴境界での動作 |

### 画像・出力・D2（6件）

| スイート | 主なテスト項目 |
|---|---|
| `MediaChecks` | 表と画像の表示・移動、SQLite画像、画像クリップボードの寿命 |
| `ImageSizingChecks` | 画像の縦横比・描画寸法・DPI、破損メタデータ |
| `ExportChecks` | Markdown出力の名前衝突、相対メディア参照、欠損の代替画像、既存ファイル保護 |
| `DocxChecks` | Wordの書式・表・画像・D2と欠損時のレポート |
| `D2PolicyChecks` | ローカルPNG／JPEGの参照検査、非対応構文と壊れた画像の拒否 |
| `D2Checks` | D2フェンス・描画キャッシュ・エラー・出力。実CLIは `--d2` 指定時 |

### ダイアグラム（19件）

| スイート | 主なテスト項目 |
|---|---|
| `DiagramModelChecks` | 図面JSONの必須項目・寸法・ID・文字・旧データ、異常値の拒否 |
| `DiagramStorageChecks` | 保存・更新・下書き分離、再接続・バックアップ、失敗時の既存データ |
| `DiagramCanvasChecks` | パレットからの追加・移動・文字編集、方向別の範囲選択、保存 |
| `DiagramRenderingChecks` | PNGの寸法・画素・現行色と旧色、選択枠の除外、過大画像の拒否 |
| `DiagramImportChecks` | 既存図面の取込・置換・取消、ID・名前・挿入先の保持 |
| `DiagramLifecycleChecks` | 呼び出し・終了の確認、ページ切替後の挿入、下書きと保存失敗 |
| `DiagramOpenSaveChecks` | 起動ボタン、固定ID、空図面の保存、同じ図面の再編集 |
| `DiagramMarkdownIntegrationChecks` | 本文参照の挿入、PNG解決、再編集時の重複防止、図面間の独立性 |
| `DiagramDraftRecoveryChecks` | 自動下書きから再起動・復元・確定、途中保存からの二重挿入防止 |
| `DiagramEditingChecks` | 図形描画・吹き出しの配置、線付きコピー、削除・内容置換と履歴 |
| `DiagramConnectorChecks` | 接続経路・図形移動への追従、旧ポートID・保存済み中継点、線種・矢印 |
| `DiagramShapeToolbarChecks` | 図形の回転・反転・ズーム、図形と接続線の色の一括設定・保存 |
| `DiagramClipboardChecks` | 編集用データと2倍画像のコピー、外部PNG貼り付け、カット・Undo／Redo |
| `DiagramConnectorInteractionChecks` | 接続線の作成・中央ハンドル・端点の付け替え、現行プロパティ、履歴 |
| `DiagramStructureChecks` | グループ・コンテナ・レーンの移動／拡縮、入れ子・所属・循環拒否 |
| `DiagramAssetChecks` | PNG・JPEG・SVG、外部参照拒否、画像の保存・重複排除・削除 |
| `DiagramStructurePersistenceChecks` | 図形と画像の階層・グループ・折りたたみの下書きと保存・再編集 |
| `DiagramExportChecks` | 外部JSON、Markdown画像化と欠損レポート、Word／ExcelへのPNG埋め込み |
| `DiagramFileRoundTripChecks` | 外部JSONの取込・書き出し、図面ID・名前・本文参照を保持した保存 |

### テスト選択（1件）

| スイート | 主なテスト項目 |
|---|---|
| `AffectedChecksChecks` | 影響範囲・成功記録・全件実行の優先、旧名・カテゴリ・不正指定 |

## 過去の検証記録

2026-11-28のダイアグラム追加時の検証結果：

- `--affected` は実行条件の変更により44/44スイートを選択し、2,832チェック成功。
- ステップ1の保存操作を実際のツールバーボタンから確認する形へ補強した後、同じ `--affected` はDiagramStep1Checksだけを選択し、6チェック成功。変更理由は当該テストファイルのみ。
- 成功記録更新後の無変更状態は `--affected --dry-run` で0/44スイートとなることを確認。
- この検証で未編集図面の下書き作成、親子の終了確認が重なる場合の親終了再開、起動ボタン追加後の最小ツールバー幅の3不具合を修正。
- NU1900（NuGet脆弱性情報の取得失敗）と既存AVA3001警告あり。実D2 CLI統合用の `--d2` は今回追加指定していない。実機確認・配布ビルド・GitHub掲載は未実施。

ステップ6追加時の回帰は、新規入力・テスト構成の拡張により `--affected` が49/49スイートを選択しました。ステップ／カテゴリの重複排除と不明値の拒否も検証します。実機の操作感やOS間の専用クリップボード形式の互換性はヘッドレステストの保証外です。

2026-11-28のステップ6最終回帰：`--affected` が49/49スイートを選択し、2,963チェック成功。ステップ4〜6の追加操作を含む。実行ログ：`/tmp/vimarkdown-step6-final-affected.log`。

2026-11-28のステップ7検証：初回の `--affected` は新規入力・依存関係の追加により52/52スイートを選択し、3,009チェック成功。最終調整後は関連17/52スイート・277チェック成功。ログ：`/tmp/vimarkdown-step7-affected.log`、`/tmp/vimarkdown-step7-final-affected.log`。

ステップ8追加時点では全54スイート・ダイアグラム19スイートでした。当時はコンパイル確認のみで、追加スイートと直近修正を含む回帰は実行していません。
