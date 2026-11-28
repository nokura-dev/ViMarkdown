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
| `DocxExport.cs` | `DocxChecks` |
| `MarkdownExport.cs`・`ExportFileNames.cs` | MD出力・docx出力・D2出力 |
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

同じ検証を二重登録せず、19個の実体スイートを2つの軸で選びます。ステップスイートは短い操作フロー、機能スイートは境界値・失敗時・データ保持の検証を担当します。ステップ1〜8の操作フローと機能境界を検証します。ステップ8のスイートは追加済みですが、今回の実装後は未実行です。過去の成功記録を今回の保証には用いません。

| スイート | 対応ステップ | 主な保証範囲 |
|---|---|---|
| DiagramStep1Checks | 1 | 起動ボタン位置、固定ID、空図面保存、同一IDの再編集 |
| DiagramStep2Checks | 2 | 図形作成→本文参照→PNG解決→再編集、新しい行への独立した内容取込 |
| DiagramStep3Checks | 3 | 実タイマーの下書き→ウィンドウ・DB再起動→復元→確定、保存途中の参照重複防止 |
| DiagramStep4Checks | 4 | 採用図形の配置・変形・文字・保存・表示倍率 |
| DiagramStep5Checks | 5 | ツールバーUndo／Redo、実クリップボードのカット／貼り付け、右クリック構成、整列・固定ID保存 |
| DiagramStep6Checks | 6 | 実ポインター接続・中継点／線分編集・再接続・Undo／Redo、保存→本文PNG→再編集 |
| DiagramEditingChecks | 4・5・6 | 36種類の描画（一覧35種類＋テキスト）、線付きコピーのID対応、接続図形削除・内容置換と履歴、保存対象の維持 |
| DiagramConnectorChecks | 6 | 旧版互換、線モデル異常系、接続追従・経路、全線種／矢印のPNG |
| DiagramStep7Checks | 7 | コンテナ内の図形・画像をグループ化→折りたたみ→下書き→本保存→本文PNG→再編集 |
| DiagramStructureChecks | 7 | 実ポインターでのグループ移動／拡大縮小／内部編集、入れ子・自動拡張・循環拒否・レーン管理 |
| DiagramAssetChecks | 7 | PNG／JPEG／SVG、外部参照拒否、素材のJSON保持・重複排除・コピー・削除／Undo・破損拒否 |
| DiagramStep8Checks | 8 | 外部JSON内容置換→固定ID／名前保持→JSON書き出し→本保存／本文参照保持 |
| DiagramExportChecks | 8 | 外部JSON・ファイル失敗、md相対画像化・エラー、OfficeへのPNG埋め込み |
| DiagramModelChecks | 1・2・3 | JSON必須項目・版・寸法・ID・文字の保持と不正データ拒否 |
| DiagramStorageChecks | 1・3 | 新規／更新、下書き分離、失敗時の既存データ保持、再接続・バックアップ |
| DiagramCanvasChecks | 2 | パレット操作、実ポインターイベントでの選択・移動、文字入力とJSON保存 |
| DiagramRenderingChecks | 2 | PNG形式・寸法・実画素、選択枠非出力、過大画像拒否、名称メモ非表示 |
| DiagramImportChecks | 2の調整 | 取込・置換の取消、ID・名前・挿入先保持、元図面の不変性 |
| DiagramLifecycleChecks | 1・2・3 | 呼び出し取消・ページ切替、実タイマー・省略、終了確認、保存失敗・壊れた下書き |

```sh
dotnet run --project tests/ViMarkdown.Checks -- --diagram-step 1
dotnet run --project tests/ViMarkdown.Checks -- --diagram-step 2
dotnet run --project tests/ViMarkdown.Checks -- --diagram-step 3
dotnet run --project tests/ViMarkdown.Checks -- --diagram-step 6
dotnet run --project tests/ViMarkdown.Checks -- --diagram-step 7
dotnet run --project tests/ViMarkdown.Checks -- --diagram-step 8
dotnet run --project tests/ViMarkdown.Checks -- --category diagram-export
dotnet run --project tests/ViMarkdown.Checks -- --category diagram-structures
dotnet run --project tests/ViMarkdown.Checks -- --category diagram-connectors
dotnet run --project tests/ViMarkdown.Checks -- --category diagram-storage
dotnet run --project tests/ViMarkdown.Checks -- --diagram-step 3 --category diagram-recovery
```

カテゴリは `diagram-model`・`diagram-storage`・`diagram-canvas`・`diagram-rendering`・`diagram-import`・`diagram-recovery`・`diagram-editing`・`diagram-connectors`・`diagram-structures`・`diagram-assets`・`diagram-export`。必要なステップ操作フローも選びます。ステップ／カテゴリ／`--suite` を重ねてもスイートは1回だけ実行します。手動グループと `--affected` は併用せず、`--all` はグループ指定より優先します。不明なグループはエラーです。

通常のリグレッションは従来どおり `--affected` を使用します。`TestImpactRules` はモデル変更ならダイアグラム全スイート、復元UIだけならライフサイクル＋ステップ3、PNG描画なら画素検証＋描画・保存を利用するUIフローを選びます。DB下書き変更は単体保存だけでなく、保存を経由するキャンバス・取込・各ステップも対象にします。個別テストの変更はそのスイートのみ、共通の `DiagramTestSession`／`DiagramInteraction` は19スイートです。選択機構の変更、未登録入力、共有の初期化・DBスキーマ等は全件を維持します。

`AffectedChecksChecks` でこれらの対象集合が過不足なく一致すること、グループの重複排除・全件優先・不正指定を検証します。ファイル追加／削除や実行環境変更による初回全件選択は引き続き維持し、基準ができた後の局所変更を絞り込みます。

テストは一時DBを使用し、復元テストでは確定保存・下書き破棄を通さずにウィンドウと接続を解放し、同じDBを再起動します。これは復元データの保持・検出・再読込の自動検証であり、OSの強制終了や停電、実機のIME・ネイティブD&D・クリップボードを網羅するものではありません。


2026-11-28のダイアグラム追加時の検証結果：

- `--affected` は実行条件の変更により44/44スイートを選択し、2,832チェック成功。
- ステップ1の保存操作を実際のツールバーボタンから確認する形へ補強した後、同じ `--affected` はDiagramStep1Checksだけを選択し、6チェック成功。変更理由は当該テストファイルのみ。
- 成功記録更新後の無変更状態は `--affected --dry-run` で0/44スイートとなることを確認。
- この検証で未編集図面の下書き作成、親子の終了確認が重なる場合の親終了再開、起動ボタン追加後の最小ツールバー幅の3不具合を修正。
- NU1900（NuGet脆弱性情報の取得失敗）と既存AVA3001警告あり。実D2 CLI統合用の `--d2` は今回追加指定していない。実機確認・配布ビルド・GitHub掲載は未実施。

ステップ6追加時の回帰は、新規入力・テスト構成の拡張により `--affected` が49/49スイートを選択しました。ステップ／カテゴリの重複排除と不明値の拒否も検証します。実機の操作感やOS間の専用クリップボード形式の互換性はヘッドレステストの保証外です。

2026-11-28のステップ6最終回帰：`--affected` が49/49スイートを選択し、2,963チェック成功。ステップ4〜6の追加操作を含む。実行ログ：`/tmp/vimarkdown-step6-final-affected.log`。

2026-11-28のステップ7検証：初回の `--affected` は新規入力・依存関係の追加により52/52スイートを選択し、3,009チェック成功。最終調整後は関連17/52スイート・277チェック成功。ログ：`/tmp/vimarkdown-step7-affected.log`、`/tmp/vimarkdown-step7-final-affected.log`。

ステップ8追加後は全54スイート・ダイアグラム19スイートです。今回はコンパイル確認のみで、追加スイートと直近修正を含む回帰は未実行です。選択範囲出力は優先度Bの後続対応として対象に含めません。
