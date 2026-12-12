# 地形纹理来源与许可（V2.1）

三张正式地形纹理来自 Poly Haven 的真实扫描材质，只取 Diffuse（颜色）贴图的 2K PNG，经 `Tools/PrepareTerrainTextures.py` 离线加工为 512×512 RGB PNG。未使用法线、粗糙度、置换或 AO 贴图。

| 游戏纹理 | TerrainDef | Poly Haven 素材 | 页面 | 作者 | 扫描尺寸 | 源文件 MD5（2K PNG） |
|---|---|---|---|---|---|---|
| `Textures/RimRacing/Terrain/Asphalt.png` | RR_Asphalt | Asphalt Track（`asphalt_track`） | https://polyhaven.com/a/asphalt_track | Dimitrios Savva | 2.0 × 2.0 m | `b7df6b346da0b9faa4a6c2f4b480c002` |
| `Textures/RimRacing/Terrain/PitAsphalt.png` | RR_PitAsphalt | Clean Asphalt（`clean_asphalt`） | https://polyhaven.com/a/clean_asphalt | Dimitrios Savva | 2.1 × 2.1 m | `05b7b0221d78523b26dfd1679aed3ac0` |
| `Textures/RimRacing/Terrain/Gravel.png` | RR_Gravel | Clean Pebbles（`clean_pebbles`） | https://polyhaven.com/a/clean_pebbles | Dario Barresi（处理）、Charlotte Baglioni（摄影） | 2.0 × 2.0 m | `e76d2d794149293004731e99101ac753` |

下载地址形如 `https://dl.polyhaven.org/file/ph-assets/Textures/png/2k/<id>/<id>_diff_2k.png`；MD5、作者和尺寸取自 Poly Haven 公开 API（`api.polyhaven.com/files/<id>`、`/info/<id>`），2026-12-11 核对，下载文件 MD5 一致。

**许可**：Poly Haven 全部资产以 CC0 1.0（公有领域贡献）发布，见 https://polyhaven.com/license ，可商用、可修改、无需署名。仍在 `CREDITS.md` 中致谢作者。

**复现**：

```
python -m pip install numpy pillow
python Tools/PrepareTerrainTextures.py
```

脚本下载源图到 `Tests/Output/terrain-sources`（不入库），校验 MD5 后写出三张纹理并打印统计值。源图不随仓库或发行包分发。
