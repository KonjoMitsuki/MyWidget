# ウィジェット開発ガイド

本体を変更せずに、`Widgets` の直下へフォルダーを追加できます。API v1 では、1 種類につき定義ファイルと DLL を 1 つずつ用意します。配布版には、クリック回数を保存する動作サンプルが入っています。

## サンプルを基に作る

1. ソースの `src/Widgets/Sample` を別名でコピーします。`bin` と `obj` はコピーしません。
2. プロジェクトファイルの名前を変え、クラス名、名前空間、`Id`、`Name` を変更します。`DesktopWidgets.Api` への参照は残します。
3. 同じフォルダーの `manifest.json` を更新します。`assembly` はビルド後の DLL 名に、`entryType` は名前空間を含むクラス名に合わせます。
4. GitHub Actions の「Desktop Widgets for Windows」を実行します。`src/Widgets/*/*.csproj` を個別にビルドするため、ソリューションに新しいプロジェクトを登録する必要はありません。
5. 成果物「Widgets-only」を展開し、必要なウィジェットのフォルダーだけを EXE の隣の `Widgets` にコピーします。「ウィジェット管理」で「再読み込み」を押し、入手元を確認してから許可します。

Windows の開発環境で手元のプロジェクトを試す場合は、対象の `.csproj` を指定してビルドできます。

```powershell
dotnet build src/Widgets/Sample/Sample.csproj --configuration Release
```

配布するのは `bin/Release/net48` にできたウィジェットの DLL と `manifest.json` です。共通の `DesktopWidgets.Api.dll` は本体側のものを使います。API v1 は .NET Framework 4.8、WPF、共通 API だけで動く単一 DLL を想定しています。プラグイン専用の依存 DLL を探索する仕組みはありません。

## ファイル構成と定義

```text
DesktopWidgets/
├─ DesktopWidgets.exe
├─ DesktopWidgets.exe.config
├─ DesktopWidgets.Api.dll
└─ Widgets/
   └─ Sample/
      ├─ manifest.json
      └─ Sample.dll
```

```json
{
  "id": "sample",
  "name": "動作サンプル",
  "apiVersion": 1,
  "assembly": "Sample.dll",
  "entryType": "DesktopWidgets.Sample.SampleWidget",
  "width": 312,
  "height": 184,
  "refreshSeconds": 0
}
```

| キー | 条件 |
|---|---|
| `id` | 英小文字で始まる 1〜64 文字。英小文字、数字、下線、ハイフン、ピリオドが使えます。同じ ID が複数あると、どれも実行しません。 |
| `name` | 一覧に表示する名前。最大 80 文字です。 |
| `apiVersion` | 現在は整数の `1` です。 |
| `assembly` | 同じフォルダーにある DLL のファイル名。パス、リンク、64 MiB を超える DLL は使えません。 |
| `entryType` | 引数なしの公開コンストラクターがあり、`IWidget` を実装する公開クラスの完全名です。 |
| `width`、`height` | 初期サイズを WPF の論理単位で指定します。省略時は 312 × 184、最小は 184 × 124、最大は各 8192 です。 |
| `refreshSeconds` | 起動時の初回更新に加えて定期更新する場合は 5〜86400 秒。省略または 0 なら、その後は手動で更新します。 |

定義は UTF-8 で 64 KiB までです。アプリは定義と DLL の内容を照合します。どちらかを変更すると、同じ ID でも承認し直す必要があります。

## 起動から終了まで

契約は `src/DesktopWidgets.Api/IWidget.cs`、実装例は `src/Widgets/Sample/SampleWidget.cs` にあります。

```csharp
public interface IWidget : IDisposable
{
    string Id { get; }
    string Name { get; }
    Task InitializeAsync(IWidgetContext context);
    FrameworkElement CreateView();
    Task RefreshAsync(CancellationToken token);
}
```

本体はカードごとに新しいオブジェクトを作ります。各メソッドの呼び出しは WPF の UI スレッドから始まります。重い同期処理や独自の常時タイマーは避けてください。

1. `InitializeAsync` でコンテキストを受け取り、通常設定を読みます。ネットにつながっていなくても初期化できるようにします。
2. `CreateView` で、他の画面に属していない新しい WPF 要素を返します。親に合わせて伸縮できるようにします。
3. `RefreshAsync` で必要なデータだけを取得し、変更のある部分を更新します。非表示、停止、削除で中断できるように、受け取ったトークンを通信処理にも渡します。
4. `Dispose` でイベント購読などを解除します。初期化の途中で失敗した状態でも呼び出せるようにします。

同じカードを同時に更新しません。更新処理が例外を返すと、本体は失敗として記録し、定期更新の再試行間隔を延ばします。初期化や表示の作成に失敗したカードは停止します。DLL は本体と同じプロセスで動くため、応答しないコードやイベント処理での例外がアプリ全体に影響することがあります。

カード独自の設定欄が必要な場合は、任意のインターフェース `IWidgetSettings` も実装します。「ウィジェット管理」の「詳細」を開くたびに、`FrameworkElement CreateSettingsView()` で新しい要素を返してください。サンプルでは見出しを変更し、`SetSetting` で保存しています。

## 共通サービス

| API | 用途 |
|---|---|
| `InstanceId` | 配置ごとに異なる ID。複製時には新しい ID を発行します。 |
| `Lifetime` | インスタンスの終了を伝えるキャンセルトークンです。 |
| `GetSetting(key, fallback)`、`SetSetting(key, value)` | 通常設定を文字列で読み書きします。`null` を書くと削除します。複製やレイアウトの書き出しに含まれます。 |
| `Cache.Read(key)`、`Cache.Write(key, bytes, lifetime)`、`Cache.Remove(key)` | 期限付きのバイト列を扱います。未保存や期限切れなら `null` を返します。保存期間は最長 7 日です。 |
| `Credentials.Read(key)`、`Credentials.Write(key, secret)`、`Credentials.Remove(key)` | Windows 資格情報マネージャーで認証情報を扱います。秘密の値を通常設定、キャッシュ、ログに書かないでください。 |
| `Http.GetAsync(uri, token, bearerToken)` | HTTPS の GET を実行し、バイト列を返します。トークンは省略可能です。上限は 25 秒、応答は 4 MiB です。Cookie の共有や自動リダイレクトは行いません。 |

設定、キャッシュ、認証情報のキーは、半角英数字か下線で始まる 1〜64 文字です。2 文字目からはピリオドとハイフンも使えます。通常設定は 1 項目 8192 文字まで、合計 128 項目かつキーと値を合わせて 32768 文字までです。キャッシュと認証情報は複製先に引き継ぎません。

## 外観を合わせる

背景、角丸、枠線、影、透明度は本体が描画します。文字やボタンの色には次のように動的リソースを使うと、テーマの変更が反映されます。

```csharp
var label = new TextBlock { Text = Name };
label.SetResourceReference(TextBlock.ForegroundProperty, WidgetResources.Foreground);
var button = new Button { Content = "更新" };
button.SetResourceReference(Control.BackgroundProperty, WidgetResources.Accent);
button.SetResourceReference(Control.ForegroundProperty, WidgetResources.OnAccent);
```

補助テキストには `WidgetResources.Muted`、淡い背景には `WidgetResources.AccentTint` を使えます。通常モードでは他のアプリからフォーカスを奪わないため、キーボード入力が必要な設定には本体の設定画面を利用してください。
