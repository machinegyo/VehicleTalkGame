// [ゲーム開発 / Unity] 乗員の会話を重視したビークルゲームプロジェクト
// Copyright machinegyo

/// <summary>
/// 演出の種類。値(並び順)を変えると、InspectorのVfxHubに登録済みの設定がずれるので、
/// 追加は末尾に足す。
/// </summary>
public enum VfxKind
{
    PrimaryFlash,   // フラッシュ
    PrimarySmoke,   // スモーク
    ExhaustSmoke,   // 排煙
    DustTrail,      // 砂煙
    ContactSpark,   // 弾かれた火花
    ContactDebris,  // 貫通時の破片・煙
    BurstEffect     // バースト
}
