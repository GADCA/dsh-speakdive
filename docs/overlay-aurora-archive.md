# Working 胶囊外圈极光 · 存档（v18）

> 以下是历史实现。1.3.0 预览版使用 [CapsuleRenderer](../src/VoiceWake/CapsuleRenderer.cs)，前一版的 OverlayForm 可以在提交 `136eba1` 中查阅。

> 2026-12-17：working 展开态改成「简化胶囊 + 左侧思考球」后，**外圈流光在 Working 态停用**。
> 这套特效没有删：它仍然在源码里（聆听 / Thinking / Final / Reply 等旧状态照常使用），
> 完整旧版快照在 git **commit `361e8a6`** 的 `src/VoiceWake/OverlayForm.cs`。

## 现在源码里还在哪里

- `OverlayForm.RenderField()` 里与 `working` / `wt` 有关的旧分支**仍然保留**（`bool working = _mode == Mode.Working;`
  `float wt = ...`、`d = Lerp(dCap, dBall, wt)`、`working ball` 等）。
- 现在 `Render()` 把 `Mode.Working` 路由到新的 `RenderWorkField()`（简化胶囊 + 左侧球 + 球会滑到中间），
  所以旧的 Working 分支暂时不会走到；其它模式仍然调用 `RenderField()`，因此外圈极光本身没有丢。
- `BuildTables()`、`PaletteRaw()`、`BallPaletteRaw()`、`RIB` / `ROff` / `RAmp` / `RK` / `RSpeed` /
  `RPhase` / `RW` / `RDW` / `RM` / `RSpeedW` / `RPhaseW` / `RInten` / `RWhite` / `RColOff`、
  `HotSig/HotAmp`、`Bl1..Bl4`、`Clouds`、`OrbBand` 等完整保留。
- 回看旧版：`git show 361e8a6:src/VoiceWake/OverlayForm.cs > old-overlay.cs`。
- 恢复旧 Working 外观：把 `Render()` 里的 `if (_mode == Mode.Working) RenderWorkField(); else RenderField();`
  改回只调 `RenderField()`（并对照 `361e8a6` 的 `_workMorph` 旧参数：当时 0=胶囊、1=中心球）。
  注意 2026-12-17 新版的 `_workMorph` 语义仍一样，但动画参数改成了两段式线性步进。

## 这套外圈极光是怎么做的（备忘）

1. **线性光累加**：整帧在 2× 超采样下逐像素写入 `_fldPx`（先按线性光相加，再 `Lin2Srgb` tone-map，
   最后 `Composite()` 下采样 4→1 像素并 premultiply）。所以多条光带叠加会「越叠越白发亮」，不会像
   GDI+ SourceOver 那样把颜色平均成灰。
2. **7 条沿胶囊周长的浪带**：`k=0..6`。每条在周长参数 `u∈[0,1]` 上：
   - 法向偏移 `off = ROff[k] + RAmp[k] · sin(TAU·RK[k]·u − RSpeed[k]·phase + RPhase[k])`
   - 宽度 `wid = RW[k] + RDW[k] · (0.5+0.5 sin(TAU·RM[k]·u − RSpeedW[k]·phase + RPhaseW[k]))`
   - 亮度按到边界的距离 `d` 的高斯 `exp(-((d-off)/wid)²)` 累加，颜色取 `PaletteRaw(u + RColOff[k])`
     再按 `RWhite` 混白；`RInner[k]` 的两条内浪只在高光窗口（右三分之一 / 下侧）出现；
   - 外层 5 条用 `neon` 调光（听写时暗，Thinking/Final/Reply/旧 Working 时亮）。
3. **边线 + 四段 bloom**：`HotSig/HotAmp` 的白色热线、`SkinIn/Out` 的色皮、`InnerHaloAmp` 内晕、
   `Bl1..Bl4`（σ 2.2/4.5/9/14 逻辑 px）外晕，同样都按周长 `u` 取调色板色。
4. **内部体积光**：8 个高斯云团（`BuildClouds`，右下偏紫/青/粉），只在 `d<0` 的胶囊内部合成；
   Bloom 之外用 `CullDist=18` + `FadeBand=6` 平滑收到 0，避免窗口边缘硬切。
5. **性能**：`Parallel.For` 按行算 2× 像素（150% DPI：1248×426），向量层（文字/麦克风/声波条/星芒/
   ⋯）另画到 `Format32bppPArgb` 的 `_vec` 再 `Composite()` 叠加。
