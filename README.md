# BlendShape Bone Fitter

髪や尻尾を BlendShape で伸縮したときに、メッシュに合わせてボーンの関節位置を調整する NDMF コンポーネントです。ビルド時に処理が完了するので、アップロード後にスクリプトを実行する必要はありません。

## インストール

Unity 2022.3 と NDMF 1.15.1 以上の 1.x が必要です。補正は VRChat と Generic を含む NDMF の全プラットフォームで有効です。計算には NDMF も依存している Unity Mathematics 1.2.6 を使います。

1. VCC または ALCOM に [Aklva VPM](https://aklva.github.io/vpm/) を追加します。手動登録用 URL は `https://aklva.github.io/vpm/index.json` です。
2. NDMF を導入したプロジェクトのパッケージ管理画面で **BlendShape Bone Fitter** を追加します。

## 使い方

1. 対象の Skinned Mesh Renderer の BlendShape を好みの値に設定します。
2. 同じオブジェクトで **Add Component → Aklva → BlendShape Bone Fitter** を選びます。別のオブジェクトに追加した場合は Renderer を指定します。
3. **BlendShape** で使用する形状を選び、**Root Bone** に動かす最初の関節、**End Bone** に末端のスキンボーンを指定します。途中の関節は親子関係から決まります。
4. NDMF のプレビューで表示を確認します。曲げた状態では関節位置の違いが分かりやすくなります。プレビューには複製メッシュと NDMF の代理ボーンを使います。編集元の Transform や PhysBone のギズモは動きません。

## 補正の仕組み

ビルドの Resolving で Modular Avatar の変換や Avatar Optimizer の最適化に先立って処理します。Renderer の値に合わせてフレーム間の頂点変位を補間し、バインド姿勢で各関節と隣接ボーンにウェイトを持つ頂点を集めます。

担当頂点の中心は関節から離れていることがあります。そこで関節間隔とチェーンの向きから距離に応じた重みを決め、近傍の三次元変位を一次式で近似します。薄い断面でも安定するように倍精度で中心化し、計算が不安定な場合は近傍の重み付き平均を使います。関節位置での推定値から親の変位を引き、親の座標系で localPosition に加算します。複製した Mesh の bindposes に逆移動を入れるため、バインド姿勢では伸縮が二重にかかりません。描画範囲は補正後の Root Bone を基準に広げます。BlendShape、ウェイト、マテリアルは維持されます。

## 対応範囲と制約

- ビルド時の静的な値が対象です。同じアバター内の Renderer と有効な BlendShape を指定した後、値が 0 の設定ではボーンの検証と補正を省略します。正のフレームを持つ形状の 0 から最終フレームまでに対応します。実行時の値の変化には追従しません。
- Mesh の Read/Write を有効にしてください。1 Renderer で同時に有効にできる値が 0 以外の設定は 1 件です。
- Root から End まで分岐のない 2 関節以上を指定します。Root の親はその Renderer の Transform またはスキンボーンにしてください。各関節と、スキンボーンである Root の親には、一意で逆変換可能な bindpose が必要です。
- 直接ウェイトがない関節も隣接ボーンの頂点から推定します。近傍の頂点が不足する場合、範囲外のスキンボーンが配下にある場合、別 Renderer と対象ボーンを共有する場合は処理を中止します。
- 表面から内部の関節位置を一意には決められません。片側に偏った頂点、急な折り返し、局所的に複雑な変形では誤差が生じます。回転・スケール、PhysBone の半径や終端オフセットは変更しません。子オブジェクトは通常の親子関係に従って移動します。

## 開発

Unity Test Framework の EditMode で `Aklva.BlendShapeBoneFitter.Tests` を実行します。テスト用メッシュと階層は実行時に生成されます。汎用ビルドとプレビューの統合テストには NDMF を使います。

`package.json` のバージョンと一致する `vX.Y.Z` タグを push すると、GitHub Actions がタグごとに VPM 用 ZIP を作成します。公開直前にタグが削除されている場合や、参照先が作成時のコミットと異なる場合は公開を中止します。タグの移動・削除を防ぐには GitHub のルールセットで `v*` を保護してください。公開後に Aklva/vpm の Build Repo Listing を実行します。

MIT License
