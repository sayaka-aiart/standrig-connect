# 表情・母音 / Expressions and visemes

StandRig本体で表情と口形を登録し、**画像込みモデル（.srig）**を書き出します。Connectの「モデル」で読み込むと「表情・母音」タブから再生できます。既存の画像込み `.json` も対応します。登録データのないモデルは従来どおり再生できますが、表情・母音の選択はできません。

Connectは登録済みのデータを再生します。登録・編集と `.exp3.json` の読込・書出しは[StandRig本体](https://github.com/sayaka-aiart/StandRig/blob/main/docs/FACIAL.md)で行います。登録だけで未作成の口メッシュやキーフォームが生成されることはありません。表情はAdd／Multiply／Overwriteとフェード、母音は絶対値の口形と作成済みBlend Shape用パラメータの両方に対応します。Cubism SDKと完全一致する評価を保証するものではありません。

## アプリでの操作

- 表情を選び「表情を適用」。強度スライダーは選択した表情をその強度で適用します。表情の切り替え・解除は登録した時間でフェードします。
- 「あ・い・う・え・お・無音」は登録済みの項目のみ使用できます。無音は登録した口形を適用し、「母音を解除」は現在の追従・モーション入力へ戻します。
- 「表情・母音をすべて解除」は両方を即時解除します。片方のみの解除もできます。

通常入力 → トラッキング → 待機の加算 → 読込モーション → 表情 → 母音 → 数値API上書き → 物理 → 描画の順です。表情・母音は毎フレーム新しい入力に適用し、前フレームの結果へ累積しません。Multiplyの半目は瞬きと併用できます。Overwriteの目開きは追従より優先されます。母音は登録した口の項目で表情より優先します。数値APIの上書きが期限切れになると、選択中の表情・母音も反映した現在の入力に戻ります。

表情・母音の選択は解除またはモデル切替・描画停止まで継続します。モーションの一時停止・停止では解除しません。操作画面の最小化・トレイ格納中もフェードと再生を継続し、同じ描画結果をOBS／Spout2へ出力します。スロットは登録データを含むモデルを保存しますが、再生中の選択・強度は保存しません。

## Perfect Syncのトラッキング

1. StandRigの「姿勢・再生」で **ARKit 52項目を追加** を押します。キャラクターに合わせて各パラメーターに変形を付け、画像込みモデル（.srig）を書き出します。
2. Connectの「モデル」で開き、「配信」でトラッキング入力を有効にします。
3. Connectの **Perfect Sync** タブで入力元を選び、「受信開始」を押します。

| 入力元 | 設定 | 受信データ |
| --- | --- | --- |
| iFacialMocap | PCとiPhoneを同じネットワークに接続し、アプリに表示されるiPhoneのIPv4を入力。UDP 49983を使用 | ARKit係数、頭と左右の目の回転 |
| VBridger | VMC出力を有効にし、送信先に `127.0.0.1` とConnectのポート（初期値 `39540`）を指定。ARKit名（例 `mouthSmileLeft`）は自動割り当て。独自名は下記の画面で割り当て | VMCで送られた表情係数。VBridgerのVMC出力は頭・目・体の回転を提供しません |

受信した係数は `mouthSmileLeft → ParamARKitMouthSmileLeft` のように対応するモデルのパラメーターへ入ります。各値は0〜1で、左右を独立して扱います。`mouthSmile_L` のような短縮名も受信できます。VMCでは `Blend/Apply` ごとに反映します。受信表示の項目数から、送信側で有効なARKit項目を確認できます。

外部入力を開始するとトラッキングの入力元が切り替わります。データが約0.5秒途切れると追従を解除します。「受信停止」を押すとカメラ入力に戻ります。ARKitパラメーターがあるモデルでは、通常の目の開閉・眉・口の追従も重ねる場合に「ARKitモデルでも標準の目・眉・口を併用」を有効にします。既存の標準モデルでは受信した係数から目や口の基本パラメーターを動かせます。

[Apple ARKitの係数一覧](https://developer.apple.com/documentation/arkit/arfaceanchor/blendshapelocation) · [iFacialMocap通信仕様](https://www.ifacialmocap.com/for-developer/) · [VBridgerのVMC出力](https://store.steampowered.com/app/1898830/) · [VMC仕様](https://protocol.vmc.info/marionette-spec)


### VBridger独自出力の追加・編集

「Perfect Sync」で **VBridger（VMC）** を選び、**VMC出力の割り当て…** を開きます。「追加」で行を作り、VMC出力名とモデルのパラメーターIDを入力します。既存行の編集・削除もこの画面で行い、「保存して反映」で適用します。受信中の出力名と開いているモデルのIDが入力候補に出ます。

たとえば `MouthX` を `ParamMouthForm` に割り当てると、VBridgerから受信した値が口の形を動かします。符号反転は倍率 `-1` です。適用値は「受信値 × 倍率 + オフセット」で計算し、モデルのパラメーター範囲内に収めます。VMC出力名の大文字・小文字は区別せず、モデルのパラメーターIDは区別します。自動ARKit割り当てと同じパラメーターに値が入る場合は、編集した割り当てを優先します。設定はConnect全体で保存し、開いたモデルにあるIDにだけ適用します。

### VMC割り当てをHTTP APIで操作する

既存のローカルAPIと同じBearer認証を使用します。接続情報は `%LOCALAPPDATA%\StandRigConnect\api-session.json` にあります。[パラメーターAPIの認証手順](PARAMETER-API.md#authentication-and-discovery)

- `GET /api/v1/perfect-sync/mappings` は `revision`、`mappings`、直近フレームの `receivedOutputs` を返します。モデルのパラメーターIDと値域は `GET /api/v1/parameters` で取得できます。
- `PUT /api/v1/perfect-sync/mappings` に取得した `revision` と更新後の **一覧全体** を送ります。追加は行を足し、編集は行を置き換え、削除は行を除きます。保存済み一覧と新しいリビジョンを返します。リビジョンが古い場合は409なので、GETし直して変更を反映してください。

```json
{
  "revision": "GETで取得したリビジョン",
  "mappings": [
    {"outputName": "MouthX", "parameterId": "ParamMouthForm", "scale": 1, "offset": 0}
  ]
}
```

本文は `application/json`、最大32 KiB、100件まで。倍率とオフセットは省略時に1と0です。同じパラメーターIDへ複数行を登録すると400になります。設定保存後は受信中の値にも反映されます。通信が途切れた場合は通常のトラッキングと同じ時間で適用を解除します。パラメーターをスクリプトから一時的に直接操作する場合は、既存の `POST /api/v1/parameters/set` を使えます。

## HTTP API

既存[パラメータAPI](PARAMETER-API.md)と同じ `http://127.0.0.1:22036`、Bearer認証、ループバック限定の接続を使用します。認証情報は `%LOCALAPPDATA%\StandRigConnect\api-session.json`。全リクエストで認証が必要です。本体サービスの起動は不要です。

### GET `/api/v1/facial`

`modelSession`、`presets`（`facialPresets`と同じ登録一覧）、`state`（`expressionId`・オンの表情の一覧 `activeExpressions`（オンにした順）・各レイヤーの現在の重み・`transitioning`）、`acceptedSequence`、`appliedSequence`、`pending`、`error`を返します。描画モデルがない場合はセッション・一覧・状態がnullです。状態は描画スレッドから約10Hzで公開し、指示反映時にも更新します。描画自体の更新頻度を制限するものではありません。

### POST `/api/v1/facial`

`Content-Type: application/json`。外側のオブジェクトには以下の2項目だけを指定します。内側の `command` はStandRig本体と同じ形式です。

```json
{"modelSession":"GETで取得したID","command":{"action":"expression","id":"smile","strength":1}}
```

| command | 動作 |
| --- | --- |
| `{"action":"expression","id":"smile","strength":0.5}` | 表情を選択。省略時の強度は1 |
| `{"action":"expression","id":"glasses","stack":true}` | ほかの表情を残したまま重ねる（眼鏡・照れ・涙などの切り替え） |
| `{"action":"expression","id":"glasses","strength":0,"stack":true}` | 重ねた表情のうち、その表情だけをフェード解除 |
| `{"action":"viseme","id":"A","strength":1}` | 登録済み母音を選択 |
| `{"action":"visemes","weights":{"A":0.6,"I":0.4}}` | 登録済み母音を混合 |
| `{"action":"clear","layer":"expression"}` | 表情だけフェード解除 |
| `{"action":"clear","layer":"viseme"}` | 母音だけフェード解除 |
| `{"action":"clear","immediate":true}` | 両方を即時解除 |

母音IDは `A` / `I` / `U` / `E` / `O` / `Silence`。強度・各重みは有限数の0～1です。重みの合計が1を超える場合は正規化し、1未満の残りは現在の入力から補います。空または全ゼロの重みは母音を解除します。未登録ID、未知・重複フィールド、文字列の数値、範囲外の値は拒否し、既存状態を維持します。

成功は **202 Accepted** と `{accepted:true,modelSession,sequence}`。これは受付であり、描画への反映完了ではありません。描画スレッドが順番に処理し、GETの `appliedSequence` と `state` で反映を確認します。`error` は描画側の指示処理エラーです。キューは最大32件で、満杯なら429を返すため少し待って再試行します。全クライアントとUIで1つのキューを共有し、後から反映した指示が選択状態を更新します。

モデル切替後は一覧と `modelSession` を再取得してください。古いセッション／モデル未読込は409、形式不正は400、認証なしは401、ブラウザOriginなどは禁止403、本文32KiB超は413です。表情APIにTTLはありません。数値APIのTTLとは異なり、選択は解除まで継続します。モデルやスロットへの永続編集は行いません。音声リップシンクの適用中に母音の指定・混合・解除または全解除を行うと、音声の自動適用を停止して手動操作を優先します。表情だけの操作は併用できます。追加フィールド `manualVisemeVersion` は母音レイヤーに関係する手動指示の世代を示します。

## Python例

Python標準ライブラリだけで、最初の登録表情を選択します。モデルに登録済みのIDを使い、認証情報をログへ出さないでください。

```python
import json, os
from pathlib import Path
from urllib.request import Request, urlopen

credentials = json.loads((Path(os.environ["LOCALAPPDATA"]) / "StandRigConnect" / "api-session.json").read_text(encoding="utf-8"))
def request(path, body=None):
    headers = {"Authorization": "Bearer " + credentials["token"]}
    data = None if body is None else json.dumps(body).encode("utf-8")
    if data is not None:
        headers["Content-Type"] = "application/json"
    with urlopen(Request(credentials["url"] + path, data=data, headers=headers), timeout=5) as response:
        return json.load(response)

facial = request("/api/v1/facial")
if not facial["modelSession"] or not facial["presets"]["expressions"]:
    raise RuntimeError("Load a model with registered expressions first")
request("/api/v1/facial", {
    "modelSession": facial["modelSession"],
    "command": {"action": "expression", "id": facial["presets"]["expressions"][0]["id"]}
})
# To release later:
# request("/api/v1/facial", {"modelSession": facial["modelSession"], "command": {"action": "clear"}})
```

## English

Author expressions and vowel poses in StandRig, export an embedded-image `.srig`, then open it in Connect. You can also select an imported `.motionsync3.json` profile in StandRig before exporting. Connect uses the selected mouth shapes in its UI, facial API, and audio lip sync. With an imported profile selected, the playback catalog's `visemes` lists that profile's enabled shapes. The original manual registrations and stored profiles travel in the model. The `表情・母音` tab selects an expression, previews its strength, stacks expressions with checkboxes (`"stack":true` in the API, strength 0 with `stack` removes one), selects A/I/U/E/O/Silence targets and clears either or both layers. Mouth poses and authored Blend Shape banks both use the shared StandRig controller.

Order: base → tracking → additive idle → motion → expressions → visemes → explicit numeric API overrides → physics → rendering. Evaluate from fresh input every frame. Clearing restores the current underlying input. Model switch/render stop clears the facial session; motion pause/stop does not. Facial selection persists until cleared, including while minimized/in the tray. Slots preserve the catalog but do not remember transient selections.

The authenticated loopback API shares parameter API credentials. GET `/api/v1/facial` discovers catalog, model session, current weights and queue progress. POST accepts `{modelSession,command}` using the command table above and returns **202** with a sequence number; processing occurs on the renderer thread. Inspect GET state/appliedSequence/error for actual application. Maximum queue size is 32 (429 when full); maximum body is 32 KiB. Unknown fields, duplicate keys, unregistered IDs and nonfinite/out-of-range numbers are rejected. Strength/weights are [0,1]; mixtures above 1 are normalized. Below 1 leaves live input contribution. Unlike numeric overrides, facial commands have no TTL. Model changes require rediscovery (stale/no model 409). No rig/slot writes occur.

Calibrated [audio lip sync](LIPSYNC.md#english) is available separately, with an additional mouth-delay control. Manual viseme/all-clear commands suspend automatic audio application; expression-only commands coexist. The additive `manualVisemeVersion` field identifies accepted manual commands affecting the vowel layer. Sequence numbers count manual commands only. Automatic synchronization, built-in global hotkeys and a dedicated Stream Deck plugin are not included. Scripts or HTTP actions can use this API as their input boundary. The Python example uses only the standard library. No StandRig service is required during playback.

### Perfect Sync tracking

Add the full ARKit parameter set in StandRig, author deformations for the channels your character uses, then open the exported .srig in Connect. Enable tracking on the 配信 tab and open **Perfect Sync**.

- **iFacialMocap** sends ARKit coefficients and head/eye rotation directly. Enter the iPhone's IPv4 address on the same network. Connect uses UDP 49983.
- **VBridger** sends facial coefficients via VMC. Set its destination to `127.0.0.1` and the same port as Connect (default `39540`). ARKit coefficient names are mapped automatically. Add or edit custom output-to-parameter mappings in the VMC mapping dialog. Use the authenticated GET/PUT mapping API above to manage the same settings from scripts. VBridger's VMC output provides facial weights only.

A coefficient such as `mouthSmileLeft` drives `ParamARKitMouthSmileLeft` at 0–1. The channel count shows how many coefficients arrived in the current frame. UDP tracking replaces the webcam tracking while the receiver is on. The overlay expires after 0.5 seconds without frames. Stop receiving to return to webcam tracking. Standard rigs use fallback expression mappings. For ARKit rigs, the checkbox enables the standard eye, brow and mouth mappings alongside their ARKit channels.
