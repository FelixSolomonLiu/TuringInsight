# 图灵洞见字体资产锁定记录

图灵洞见将字体作为应用资源打包，确保 Windows 10、Windows 11 与不同用户字体环境下的排版一致。

## 来源与用途

- IBM Plex Sans：拉丁文字、标题、按钮和正文。
- IBM Plex Mono：百分比、温度、频率、功耗、RPM、吞吐率、HUD 与诊断数值。
- Noto Sans CJK SC：简体中文界面字形及 IBM Plex 缺字回退。

IBM Plex 固定到上游提交 `763c36ef9117782905ae010056dfbe8fd2653a25`；Noto CJK 固定到上游提交 `f8d157532fbfaeda587e826d4cd5b21a49186f7c`。

## 分发文件 SHA-256

| 文件 | SHA-256 |
|---|---|
| `IBMPlexSans-Regular.ttf` | `975DCDA37D80F038DCD143C22E33CA2D97A0CC5A929AACE1C749153B0FE1AFA5` |
| `IBMPlexSans-Medium.ttf` | `331C8639D7598B2CDE62A911A71DB195E30CB655CD6BDF2E324A7E984955F907` |
| `IBMPlexSans-SemiBold.ttf` | `A20CAF8286023A6A7A85E40B1D2A4AE9FC3E3B1F9EDA8F4C542DD4986AF67BB1` |
| `IBMPlexMono-Regular.ttf` | `7C6FBDDCA4B700BE918F5F6183D9BD4464FA427FE435F0B480D77FE2BB8C5A43` |
| `IBMPlexMono-Medium.ttf` | `98FBD727AAE340B236955879DABED4D991AAC9E8E90B3B2A67CE4A59221CC97C` |
| `IBMPlexMono-SemiBold.ttf` | `F04D7C488DDF7D1FA99F2574EFC3406EA4CBE17BB1AF3A1AB960F84D0C96A172` |
| `NotoSansCJKsc-VF.ttf` | `990C807E79C25662A5A9ECF7F971BAEB2BF2EAB9A559E5ECF15CDFDB8561D21F` |

许可证文本位于 `LICENSES/IBM-Plex-OFL-1.1.txt` 与 `LICENSES/Noto-CJK-OFL-1.1.txt`。

## r162 字体字重校准

原始 `NotoSansCJKsc-VF.ttf` 的 wght 默认轴为 100。r162 使用 `scripts/build-cjk-fonts.py` 从锁定的源文件生成静态 400、500、600 字重，派生字体家族名为 `TuringInsight CJK`，保留源字体内的版权及许可证记录。

UI 和独立 HUD 统一引用 Overlay 程序集中的字体资源。源可变字体保留用于重建，运行包只包含静态中文字体与 IBM Plex 字体。

| 派生文件 | 字重 | SHA-256 |
|---|---:|---|
| `TuringInsightCJK-Regular.ttf` | 400 | `14954F5594ED9B27E541FD7D764D1123216BFFB3620C346764C53D2A9A66E439` |
| `TuringInsightCJK-Medium.ttf` | 500 | `286C6523699EA3A6F2974FC62D555E567BDDA1E4646D6575CC089ED309DF8CB0` |
| `TuringInsightCJK-SemiBold.ttf` | 600 | `CA8B2AC5909870BEA9F20FC76D7A7DCCE5268FF40FE0D2506A24280B0D62C315` |

字号资源集中在 `src/HardwareDashboard.Overlay/Styles/Typography.axaml`。`UiLayoutVerifier` 验证三个字重的字形、字体家族、实际字重和中文回退，并写入 `font-report.json`。

## r168 按字体家族加载

Overlay 程序集将资源分别链接到 `Assets/Fonts/Sans`、`Assets/Fonts/Mono`、`Assets/Fonts/CJK`。对应字体 URI 必须指向各自目录；Avalonia 会枚举同一资源目录，混放会导致一个数字字体请求也载入完整中文集合。

字体文件内容、上述哈希、三个字重和字符覆盖均未改变。UI 与 HUD 共用这套分组路径。布局验证额外启动冷进程，仅请求实际数字字体三个字重，记录 `font-memory-report.json`；允许 32 MiB 后端开销，防止原先约 67 MiB 的连带加载回归。此预算仅用于字体探针，不是整款应用的内存承诺。
