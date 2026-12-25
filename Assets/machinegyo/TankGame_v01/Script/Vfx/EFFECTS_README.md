# エフェクト基盤

ゲームのロジックは「何が起きたか」を通知するだけにして、見た目(演出)は購読側が決める構成です。
ロジックは演出のクラスを知らないので、演出・音・UIを足しても、ロジック側を変えずに済みます。

```
ロジック(ActorController / ProjectileController など)
   │ events.RaiseFired(info) / RaiseHit(info) / RaiseDied()
   ▼
VehicleEvents(通知の窓口)
   │ 購読
   ├─ VehicleVfxEmitter ──▶ VfxHub.Play(...) ──▶ パーティクル(プール)
   └─ 音・カメラ揺れ・UIなど、必要なものを同じ形で足せる
```

## ファイル

| ファイル | 役割 | 置き場所 |
|---|---|---|
| `VfxKind.cs` | 標準の演出の種類(enum) | プロジェクト内 |
| `VfxHub.cs` | パーティクルのプールと、再生の入口 | 車両が出るシーンに1つ |
| `VehicleEvents.cs` | 車両の通知窓口。`FireInfo`・`HitInfo` もここ | 各車両のルート |
| `VehicleVfxEmitter.cs` | 車両ごとの演出係。通知を購読して再生する | 各車両のルート |
| `ParticleAutoDestroy.cs` | 子を含めて再生が終わったら、自動で `Destroy` する | プレハブに付ける、または生成後に `AddComponent` |
| `SparkModel.cs` | 消費エネルギーから、火花の本数・速度・大きさ・広がり・向き・温度(色と輝度)を決める純粋な関数と、素材の設定(`MaterialSparkProfile`) | プロジェクト内 |
| `SparkEffect.cs` | 火花のプレハブのルートに付け、`SparkModel` の結果で、粒を発生させる | 火花のプレハブのルート |

`VfxHub` は MonoBehaviour なので、ファイル名は必ず `VfxHub.cs` にします。

## VfxHub

### 置き方
- 空のGameObjectに付ける。プレハブ化して、車両が出るシーンごとに置くのがおすすめ。
- シーンを読み込み直すと消える。置いていないシーンでは、演出は何も出ない(エラーにもならない)。全シーンで残すなら、`Awake` で `DontDestroyOnLoad(gameObject)` を呼ぶ(ルートのオブジェクトのみ)。

### 登録(Entries)
種類ごとに、プレハブを登録する。

| 項目 | 意味 |
|---|---|
| `prefab` | パーティクルのプレハブ。ルートが空のオブジェクトで、子に `ParticleSystem` がある形でもよい |
| `prewarm` | 最初に作っておく数 |
| `maxCount` | 最大同時数。超えたら、一番古いものを再利用する。重いときは、ここを下げる |
| `maxLifetime` | 終わらないもの(ループ設定など)への安全弁(秒)。超えたら、新しい発生を止める。`loop` がオンのときは使われない |
| `loop` | ループする演出として扱う。時間では止めず、`VfxHub.Stop` で止めるまで続く(「ループする演出」を参照) |

**未登録の種類は、何も起きず、エラーにもならない。**

### 再生のしかた(2通り)
```csharp
// 1) 種類で指定する(Inspectorに登録した標準の演出)
VfxHub.Play(VfxKind.ContactSpark, position, rotation, follow: null, scale: 1f);

// 2) プレハブを直接指定する(武器の.assetなど、データ側が持つプレハブ)。登録は要らない
VfxHub.Play(prefab, position, rotation, follow: null, scale: 1f);
```
- 返り値は、再生した `GameObject`(再生できなかったときは `null`)。ループする演出を止めるときに使う。
- `follow` を渡すと、そのTransformの子になって追従する。追従先が破壊されると、再生中でも一緒に消える(プールは壊れない)。
- `scale` は、プレハブのルートの `localScale` を上書きする倍率。
- 2) のプレハブには、専用のプールが自動で作られる。上限は、`VfxHub` の `prefabPoolMaxCount` / `prefabPoolMaxLifetime`。

### プレハブの条件
- 子を含めて、`ParticleSystem` が1つ以上ある(ないと、警告を出して、再生しない)。
- **Stop Action は `None`。** `Destroy` にすると、プールの要素が消える。
- `Looping` がオンのものは、登録で `loop` をオンにする(オフのままだと、`maxLifetime` で新しい発生が止まる。時間の決まった演出なら、これを使える)。

## 通知(VehicleEvents)

ロジックは、事実を通知するだけ。

```csharp
events.RaiseFired(new FireInfo { effectPrefab = weapon.muzzleFlashPrefab, scale = weapon.muzzleEffectScale });
events.RaiseHit(new HitInfo { point = p, normal = n, penetrated = penetrated, damage = d, attackerTeam = team, scale = s });
events.RaiseDied();    // 破壊(Destroy)の前に呼ぶ
```

| イベント | 渡すもの | 意味 |
|---|---|---|
| `Fired` | `FireInfo`(`effectPrefab`, `scale`, `detached`) | 発砲した。`effectPrefab` が空なら、標準の演出(`PrimaryFlash` / `PrimarySmoke`)を使う。演出は、既定で砲口(`Primary`)の子として再生され、砲身が動いても発生点に追従する。`detached` が true なら、追従せず、その場に残す |
| `Hit` | `HitInfo`(位置、法線、貫通したか、ダメージ、撃ったチーム、`scale`、`consumedEnergy`、`impactSpeed`、`alignment`、`outDirection`) | 被弾した。法線は、当たった面の外向き。`consumedEnergy` 以降は、火花の物理モデルの入力(「被弾の火花」を参照) |
| `Died` | なし | 撃破された |

- `scale` が 0 以下のときは、1 として扱う。
- 被弾の通知は、撃破の処理(車両が消える処理)より**前**に呼ぶ。消えた後だと、演出が出ない。
- `RaiseHit` は、当たった車両の `VehicleEvents` に対して呼ぶ(`GetComponentInParent<VehicleEvents>()` で、子のコライダーからでも取れる)。

## 車両側(VehicleVfxEmitter)

| 項目 | 意味 |
|---|---|
| `Primary` | 砲口の位置(発砲の演出が出る位置と向き) |
| `Exhausts` | 排気口(排煙が出る位置)。空なら、出ない |
| `Track Dust Points` | 砂煙の出る位置。空なら、出ない |
| `Max Speed` | 全速の目安。排煙・砂煙の量の基準 |
| `Ground Mask` | 砂煙の地面判定のレイヤー。**地面だけにする**(全レイヤーのままだと、自分の車体に当たる。車両のレイヤーは外す) |
| `Burst Effect Scale` | 撃破の演出の大きさ |
| `Burst Follows Vehicle` | 撃破の演出を、車両の子として出し、残骸が動いても追従させる。ループする演出を入れるなら、オンのまま |
| `Armor Spark` | この車両の装甲の素材の、火花の設定(`MaterialSparkProfile`)。既定は鉄(`Steel`) |

- 通知を、`OnEnable` で購読し、`OnDisable` で解除する。
- 排煙・砂煙は、車両の速度から自動で出る(`Exhausts` / `Track Dust Points` を設定した場合のみ)。
- 撃破(`Died`)の後は、排煙・砂煙は止まる。再配置するときは、`ResetState()` を呼ぶ(ループする撃破の演出も、ここで止まる)。

## 被弾の火花

装甲に奪われたエネルギーを基本に、火花の本数・速度・大きさ・広がり・向き・温度(色と輝度)を決める。
計算は純粋な関数 `SparkModel.Compute`、発生は `SparkEffect`。`VehicleVfxEmitter` が、`Hit` の通知を受けて、両方を呼ぶ。

### 入力(`HitInfo`)
| 項目 | 意味 |
|---|---|
| `consumedEnergy` | 装甲に奪われたエネルギー(J)。**0以下のときは、物理モデルを使わず、`scale` だけで再生する** |
| `impactSpeed` | 衝突速度(m/s)。破片の初速の上限に使う |
| `alignment` | 正面度。0=かすめた、1=垂直 |
| `normal` | 当たった面の外向きの法線 |
| `outDirection` | 跳ね返った(または抜けた)後の進行方向 |
| `penetrated` | 貫通したか |

### 決め方
`r` は、消費エネルギーを、素材の `referenceEnergy` で割った値(0.02〜50に制限)。

| 結果 | 式 |
|---|---|
| 本数 | `baseCount × r^countExponent`(1〜`maxCount`) |
| 初速 | `baseSpeed × √r`(上限: `maxSpeed`、`impactSpeed × maxSpeedRatio`) |
| 大きさ | `grainSize × r^sizeExponent`(素材で決まり、エネルギーにはほぼ依存しない) |
| 広がり角 | `Lerp(minAngle, maxAngle, alignment × brittleness)` |
| 向き | 跳弾: `Slerp(outDirection, normal, alignment)`(かすめるほど、反射方向へ流れる)。貫通: `normal` |
| 温度(K) | `baseTemperature + (maxTemperature − baseTemperature) × r / (r + tempHalfEnergyRatio)`(飽和する曲線) |
| 色 | 温度を、`Mathf.CorrelatedColorTemperatureToRGB` で黒体放射の色にして、最大の成分が1になるよう正規化する(明るさは含まない) |
| 輝度(HDR倍率) | 温度の位置(0〜1)を `intensityExponent` 乗して、`minIntensity`〜`maxIntensity` へ補間する |
| 光源の強さ | 光源の元の強さ × 輝度 |

これらは、**見た目を作るための関係式**で、物理的に厳密なものではない。物理定数に見せた値(粒の密度や変換率)は使わず、見た目の予算(本数の上限、基準の見た目になるエネルギー)で調整する。
本数が、エネルギーの平方根ではなく、指数(`countExponent`)で増えるのも、そのため。

温度は「**見た目の温度**」。鉄の火花の現実の範囲は、およそ1800〜3100Kだが、色味を作るために、それより高い値も使える。
黒体放射で白に見えるのは、およそ6500K。4000K前後は、淡い橙〜黄色になる。**色味は温度で、白さは輝度(HDR)とブルームで出す**、と役割を分ける。
輝度は、温度の4乗(物理の式)にすると、画面で使えない幅になるので、`minIntensity`〜`maxIntensity` に圧縮している。

### 素材の設定(`MaterialSparkProfile`)
素材ごとに持つ。車両では `VehicleVfxEmitter` の `Armor Spark`。`MaterialSparkProfile.Steel` が既定値(仮の値)。

| 見た目を変えたいとき | 動かす項目 |
|---|---|
| どのくらいの衝撃で、標準の見た目になるか | `referenceEnergy` |
| 全体に、火花が多い・少ない | `baseCount` / `maxCount` |
| 衝撃の大小で、本数が増える勢い | `countExponent` |
| 飛び散る速さ | `baseSpeed` / `maxSpeed` |
| 粒の大きさ | `grainSize` |
| 正面から当たったとき、どれだけ広く散るか | `brittleness` / `maxAngle` |
| 色味(橙〜黄) | `baseTemperature` / `maxTemperature` |
| 温度が上がる速さ | `tempHalfEnergyRatio`(小さいほど、弱い衝撃でも高温になる) |
| 明るさ・白さ | `minIntensity` / `maxIntensity` / `intensityExponent` |

### 火花のプレハブの条件
- `SparkEffect` を、**プレハブのルート**に付ける(大きさの倍率を、ルートで戻すため)。
- `Sparks` に、火花の粒の `ParticleSystem` を設定する。空なら、子から最初のものを使う。
- その `ParticleSystem` の、**Emission の Rate Over Time は 0、Burst も無し**にする(粒は、スクリプトが発生させる)。`Looping` はオフ、`Duration` は短く。
- 粒の速度・大きさ・色は、**スクリプトが粒ごとに指定する**ので、`Start Speed` / `Start Size` / `Start Color` と、`Shape` モジュールは使われない。向きと広がりは、スクリプトが決める。
- 寿命、重力、`Color over Lifetime`、`Size over Lifetime`、`Renderer` の設定は、そのまま効く。
- 粒の色(`Color32`、0〜1)は、HDRの値を持てない。**色味は粒の色、発光の強さ(HDR)はマテリアルの項目**として、別々に渡す(`SparkEffect` が、`MaterialPropertyBlock` で、レンダラーに設定する)。
- 光源(`Flash Light`)は、任意。強さが輝度の倍率になり、短時間で消える。

### 火花のマテリアルの条件
- 発光の倍率を受ける **Float の項目**がある。項目名は、`SparkEffect` の `Intensity Property`(既定は `_Intensity`)と一致させる。空にすると、輝度は粒に反映されない。
- 粒の色(頂点色)を、色に掛ける。頂点色のアルファを、透明度に掛ける(`Color over Lifetime` の消え方を効かせるため)。
- 加算(Additive)の合成。テクスチャは、アルファだけで形を作る白のソフトな点でよい(色味は、粒の色が決める)。
- 輝度が1を超えて光るには、**HDRの描画**と、**ブルーム**が有効なこと。無効でも動くが、白く飛ぶ見た目にはならない。
- `Color over Lifetime` は、粒の初期色に**掛け算**される。冷える表現は、色味を変えるより、明るさと透明度の減衰で作る。
- 速度の向きに伸びる細い粒にするなら、`Renderer` の `Render Mode` を `Stretched Billboard` にする。
- 調整のとき: `SparkEffect` の `Log Params` をオンにすると、出すたびに、実際の本数・初速・大きさ・温度・輝度が Console に出る。再生中にプレハブをシーンへ置き、コンポーネントのメニュー(︙)の `Test` から、弱い・中・強い衝撃を、弾を撃たずに再生できる。
- `SparkEffect` が付いていないプレハブは、物理モデルを使わず、`scale` だけで拡大して再生する。

### 拡張
- **別の素材**(地形、壁など): 別の `MaterialSparkProfile` を用意して、その素材に当たったときの通知で使う。
- **車両同士の衝突**: `HitInfo` を作って `RaiseHit` を呼ぶ。`consumedEnergy` は衝突で失われたエネルギー、`alignment` は法線方向の割合、`outDirection` は反発の向き。衝突点で、反対向きの2方向に、半分ずつ出す形にもできる。こすれ(接線方向のすべり)で出す場合は、軸を、すべりの向きにする。

## 武器・弾ごとの演出

- **種類(見た目)**: 武器のデータ(`.asset`)に、プレハブを設定し、`FireInfo.effectPrefab` で渡す。武器ごとに、別のプレハブを割り当てられる。
- **大きさ**: データ側に倍率の項目を持たせ、`scale` で渡す。弾の口径などから、自動で決めてもよい。
- **指定がないとき**: `effectPrefab` が空なら、標準の演出に切り替わる。それも未登録なら、何も出ない。

## 既存の演出と重ならないようにする

同じ事象に、2つの仕組みで演出を出すと、二重に見える。移行するときは、片方に統一する。
- 発砲: ロジック側(発射処理)で直接生成している演出がないか。
- 被弾・撃破: 弾や車両のスクリプトが、直接 `Instantiate` している演出がないか。

直接生成したパーティクルを残す場合は、`ParticleAutoDestroy` を付ける。
```csharp
var fx = Instantiate(prefab, parent);
fx.AddComponent<ParticleAutoDestroy>();    // 子を含めて、再生が終わったら消える
```
時間の見積もりではなく、実際の再生状況で判断するので、子のLifetime、`startDelay`、再生速度を考えなくてよい。

## ループする演出(燃える煙など)

状態が続く間、出し続ける演出は、`VfxHub` の登録で `loop` をオンにして扱う。

```csharp
// 再生(追従先を渡すと、その子になって動きについていく)
GameObject fx = VfxHub.Play(VfxKind.BurstEffect, pos, rot, follow: target, scale: 1f);

// 止める(新しい発生だけ止まり、残った粒子が消えたら、自動でプールへ戻る)
VfxHub.Stop(fx);
```

- `loop` がオンの登録は、`maxLifetime` で止まらない。`Stop` するか、追従先が消えるまで続く。
- 最大同時数(`maxCount`)を超えたら、一番古いものが止まって再利用される。これは**最終の安全装置**で、数や距離に応じた管理ではない。上限は、普段は届かない大きさにしておく。
- `Stop` は、再生を頼んだ本人が、まだその演出を持っているときだけ呼ぶ(再利用されて、別の持ち主になっていると、それを止めてしまう)。追従させておけば、`transform.IsChildOf(...)` で確かめられる。
- プレハブの `Stop Action` は `None`、`Looping` はオン。煙の尾を、動きから取り残したいなら `Simulation Space` は `World`、張り付けたいなら `Local`。
- 数や距離による管理(描画距離での間引き、車両数に対する上限)や、見た目の切り替えを含む残骸の管理は、この仕組みには含まれない。必要になったら、`VfxHub` の外に、残骸の管理を足す。

## 拡張のしかた

**演出の種類を足す**
1. `VfxKind` の**末尾**に追加する(途中に入れると、Inspectorの登録がずれる)。
2. `VfxHub` に、プレハブを登録する。
3. 通知を受ける側(`VehicleVfxEmitter` など)から、`VfxHub.Play` を呼ぶ。

**通知を購読する処理(音、UIなど)を足す**
1. `VehicleEvents` を取得して、`OnEnable` で購読し、`OnDisable` で必ず解除する(`VehicleVfxEmitter` と同じ形)。
2. ロジック側は、変えなくてよい。

**通知の種類を足す**
- `VehicleEvents` にイベントと `Raise` メソッドを足す。増やしすぎると流れが追いにくくなるので、足りないときだけ増やす。

## 困ったとき

| 症状 | 確認すること |
|---|---|
| 何も出ない | シーンに `VfxHub` があるか / その種類(またはプレハブ)が登録されているか / `VehicleEvents` が車両のルートにあるか / `Primary` などの位置が設定されているか |
| 警告「ParticleSystem がありません」 | プレハブの子を含めて、`ParticleSystem` があるか |
| 同じ演出が二重に出る | 「既存の演出と重ならないようにする」を確認 |
| 砂煙が出ない・おかしい | `Ground Mask` が地面のレイヤーだけか / `Track Dust Points` が空でないか |
| 再生が終わらない・残る | ループなら、`loop` がオンか、`Stop` を呼んでいるか。ループでないなら、プレハブが `Looping` でないか / `maxLifetime` を確認 |
| ループの演出が、数秒で止まる | `VfxHub` の登録で、`loop` がオンか |
| 火花が暗い・白く光らない・色が濁る | マテリアルに `_Intensity`(Float)があり、`Intensity Property` と名前が一致しているか / URPアセットの HDR と、カメラの Post Processing・Bloom が有効か / 色が赤く濁るなら、色空間(Linear/Gamma)の扱いを確認 |
| 車両が壊れたあとにエラーが出る | 購読を `OnDisable` で解除しているか |

## 動作環境
- Unity 6 以降と、それ以前の両方で動く(`Rigidbody` の速度は、バージョンで自動的に切り替わる)。
