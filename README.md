# RimRacing — Formula Rim

**在边缘世界，从第一辆赛车到世界冠军。**<br>
**From your first race car to a world championship.**

[简体中文](#简体中文) · [English](#english) · [中文 Q&A](#qa) · [English Q&A](#qa-english) · [下载 / Downloads](https://github.com/z-whan/RimRacing/releases) · [反馈 / Feedback](https://github.com/z-whan/RimRacing/issues)

![RimRacing race start](Workshop/race_start.gif)

---

## 简体中文

RimRacing 是为 RimWorld 1.7 制作的方程式赛车模拟与车队经营模组。你可以在殖民地建设赛道、研发赛车、培养车手，从地方俱乐部赛事一路走向 Formula Rim（FR）世界锦标赛。

你不需要亲自驾驶赛车。殖民者和 AI 车手负责驾驶、攻防与超车；你负责建设、研发、培养和比赛策略。即使从未看过赛车比赛，也可以逐步上手。

### 核心玩法

- **自由建设赛道**：手动铺设、连续赛道草图、预设赛道蓝图库、赛道认证与性能分析，以及维修通道和观众地下通道。
- **真实竞速模拟**：赛车动力学、赛车线、车手能力、交通攻防与轮胎磨损共同决定比赛表现。支持排位赛、正赛、进站换胎和最多 20 辆赛车同场竞速。
- **赛车研发与涂装**：三种不同性能定位的底盘，前后翼换装、动力升级、调校，以及带三维预览的赛车涂装工作室。
- **车手生涯**：发掘殖民者的驾驶天赋，通过练习和赛事积累经验；身体状态与驾驶风格影响表现。
- **世界锦标赛**：边缘竞速管理局（FRA）组织地方赛事及 FR 锦标赛。获取超级驾照、收购参赛席位、管理两车阵容、出征客场大奖赛，或在自建赛道承办分站。世界锦标赛独立于玩家运行。
- **观赛与指挥**：动态发动机声浪、发车信号、换胎音效、实时排名塔、车手仪表盘、镜头跟随与己方进站策略。

### 下载与安装

**[Steam 创意工坊](https://steamcommunity.com/sharedfiles/filedetails/?id=3854605817) · [前往 GitHub Releases 下载](https://github.com/z-whan/RimRacing/releases)**

- 支持版本：RimWorld 1.7；需要对应版本的 [Harmony](https://steamcommunity.com/sharedfiles/filedetails/?id=2009463077)。
- 不强制依赖官方 DLC；各 DLC 与第三方模组的组合仍需进一步试玩验证。
- 手动安装请下载发行页的 **RimRacing-v0.3.0.zip**。GitHub 自动生成的源码包需要先[编译](BUILD.md)。

1. 下载并解压发行包，将其中的 `RimRacing` 文件夹放入游戏安装目录的 `Mods` 文件夹。
2. 确认目录结构为 `RimWorld/Mods/RimRacing/About/About.xml`，避免重复嵌套文件夹。
3. 启用 Harmony 和 RimRacing，将 Harmony 排在 RimRacing 前面，然后重启游戏。
4. 从 v0.1.0 升级前请备份存档，移出旧版并重新启用 RimRacing。新版包 ID 为 deltag.rimracing。工坊版与手动安装版请选择其一。

### 如何开始

正常游玩时，为通讯台通电并接受 FRA 的赞助邀请，即可获得第一辆赛车和三个维修包。建造免费停车位、安装赛车，再派车手参加地方赛事；不必一开始就建造自己的赛道。

想直接体验职业锦标赛？在创建新游戏前，进入「模组选项 → RimRacing → 常规」，启用快速体验模式。它会提供初始赛车、驾照、参赛席位并解锁相关研究。

新游戏默认显示完整玩法介绍，也可以随时从模组设置重新打开。安装包内附中英文指南及安装说明。

### v0.3.0 与反馈

[v0.3.0](https://github.com/z-whan/RimRacing/releases/tag/v0.3.0) 重制了八站大奖赛，加入赛车工程师、车手市场和主场办赛收入。更新前请[备份存档](INSTALL.md)。查看[玩法介绍](Guides/GameplayGuide.zh-CN.md)或[源码编译说明](BUILD.md)。

欢迎通过 [Issues](https://github.com/z-whan/RimRacing/issues) 报告问题或提出建议。报告 Bug 时，请尽量注明 RimWorld 版本、RimRacing 版本、启用的 DLC、相关模组及复现步骤；如有必要可附截图或日志（请先移除个人信息）。

同样欢迎分享你觉得好玩的部分、不容易理解的操作，以及希望未来加入的内容。

### Q&A

<details>
<summary><strong>Q：对原版游戏进程影响大吗？</strong></summary>

A：设计上尽量减少影响。赛车运动是一条独立的可选发展路线，你可以经营一支职业车队，也可以继续种田、挖矿、打海盗。即使你完全不参与赛车，世界锦标赛也会在后台独立运行。

</details>

<details>
<summary><strong>Q：我不看 F1，也不懂赛车，能玩明白吗？</strong></summary>

A：可以。模组内置了中英文玩法介绍，赛车默认由 AI 驾驶，换胎策略也可以交给 AI。你甚至可以只负责造车，然后看着自己培养的殖民者在赛道上大杀四方。

</details>

<details>
<summary><strong>Q：需要自己操控赛车吗？</strong></summary>

A：不需要。你的身份更接近车队领队，而非车手。赛车的驾驶、攻防、超车均由程序控制，你负责车辆研发、车手培养、赛道建设和比赛策略。

</details>

<details>
<summary><strong>Q：比赛结果是随机生成的吗？</strong></summary>

A：不是。模组拥有独立的车辆动力学和竞速模拟系统。赛车动力、空气阻力、下压力、轮胎磨损、赛道布局、车手能力和交通状况都会实际影响比赛表现，而不是先抽一个名次，再让赛车按照结果表演。

</details>

<details>
<summary><strong>Q：必须建一条很大的赛道才能体验吗？</strong></summary>

A：不需要。你可以直接派殖民者前往世界地图上的地方赛事参赛。想自建赛道时，可以从蓝图库选择预设，或使用赛道规划器自行设计。

</details>

<details>
<summary><strong>Q：我能不能直接体验职业比赛，不想慢慢解锁科技？</strong></summary>

A：可以。在创建新游戏前，从模组设置开启「快速体验模式」。你将直接获得两辆赛车、职业参赛席位和持照车手，并解锁全部赛车相关科技，使用紧凑赛历。

</details>

<details>
<summary><strong>Q：赛车能赚钱吗？</strong></summary>

A：参加符合条件的赛事并取得好成绩可以获得奖金。不过现阶段赛车更偏向需要持续投入的娱乐及经营活动，而不是一种高效率的赚钱手段。未来会进一步完善车队经济与赞助机制。

</details>

<details>
<summary><strong>Q：殖民者的身体状况会影响驾驶吗？仿生眼有用吗？</strong></summary>

A：会。意识、视力、操作能力等身体条件均会影响驾驶表现，身体状况过差甚至无法参赛。身体强化可以带来一定优势，但不意味着装上几个仿生器官就能成为世界冠军。

</details>

<details>
<summary><strong>Q：比赛期间殖民者还能正常工作吗？</strong></summary>

A：可以。只有参与比赛的车手需要离开原有工作岗位，观众则可以根据娱乐需求自主前往观赛。比赛期间赛道会实施交通管制，也可以建设地下通道供殖民者跨越赛道。

</details>

<details>
<summary><strong>Q：会不会很吃性能？</strong></summary>

A：模组采用独立、轻量化的竞速模拟核心，而不是让二十辆赛车使用原版殖民者的寻路和行为系统。目前已经完成多次20车实机比赛测试，但大型模组整合包、超大殖民地及长期存档的性能表现仍需进一步验证。

</details>

<details>
<summary><strong>Q：需要购买 DLC 吗？</strong></summary>

A：不需要。Harmony 是目前唯一的必要前置模组。安装官方 DLC 后，部分原版势力也可能拥有自己的职业车队，但现阶段尚未完成所有 DLC 组合的完整兼容性测试。

</details>

<details>
<summary><strong>Q：支持 RimWorld 1.6 吗？</strong></summary>

A：目前仅支持 RimWorld 1.7，暂无向旧版本移植的计划。

</details>

<details>
<summary><strong>Q：可以中途加入旧存档吗？</strong></summary>

A：建议使用新存档体验。暂不保证所有旧存档、第三方模组组合及未来大版本之间的兼容性。

</details>

<details>
<summary><strong>Q：在哪里订阅工坊版？</strong></summary>

A：前往 [Steam 创意工坊](https://steamcommunity.com/sharedfiles/filedetails/?id=3854605817) 订阅，并确保已启用 Harmony。

</details>

<details>
<summary><strong>Q：这个模组收费吗？</strong></summary>

A：免费。暂时也没有收费计划。

</details>

<details>
<summary><strong>Q：主播主播什么是undercut什么是overcut</strong></summary>

A：Undercut 就是比对手更早进站换胎，利用新胎带来的速度优势，在对手完成进站后反超他。

Overcut 则是比对手更晚进站，利用留在赛道上的速度优势或对手出站后的交通损失，在自己完成进站后取得领先。

当然，如果策略没算好，两种战术最后都可能变成 Ferrari Master Plan。

</details>

感谢 GPT6.2Astra、GPT6.2sol、Gemini 4 Neon 对本项目的贡献。

---

## English

RimRacing is a formula racing simulation and motorsport management mod for RimWorld 1.7. Build circuits, develop racing cars, train drivers and take your colony from local club racing to the Formula Rim (FR) World Championship.

You are the team manager, not the driver. Colonists and AI drivers race autonomously while you make engineering, construction, driver development and strategy decisions. No prior motorsport knowledge is required.

### Features

- **Circuit construction:** freehand paving, continuous track sketches, preset circuit blueprints, certification, analysis, pit lanes and spectator underpasses.
- **Racing simulation:** vehicle dynamics, racing lines, driver attributes, traffic, overtaking and tyre wear determine on-track performance. Qualifying, races and pit stops support fields of up to 20 cars.
- **Car development:** three distinct chassis, interchangeable front and rear wings, power unit upgrades, setup choices and a livery studio with a 3D preview.
- **Driver careers:** discover talent, develop experience through practice and racing, and manage drivers' physical condition and driving styles.
- **World championship:** work with the Frontier Racing Authority (FRA), earn Super Licences, purchase a championship entry, manage a two-car team, attend away Grands Prix and host rounds at your own circuit. The championship runs independently of the player.
- **Race-day experience:** dynamic engine audio, starting lights, wheel-gun sounds, live standings, driver telemetry, camera follow and pit strategy control for your own cars.

### Download and installation

**[Steam Workshop](https://steamcommunity.com/sharedfiles/filedetails/?id=3854605817) · [Download from GitHub Releases](https://github.com/z-whan/RimRacing/releases)**

- Requires RimWorld 1.7 and a compatible version of [Harmony](https://steamcommunity.com/sharedfiles/filedetails/?id=2009463077).
- No official DLC is required. Compatibility across all DLC and third-party mod combinations has not yet been fully tested.
- For manual installation, download **RimRacing-v0.3.0.zip** from the release assets. The [source snapshot](Source) requires a [local build](BUILD.md).

1. Extract the `RimRacing` folder into your game's `Mods` directory.
2. Confirm that `RimWorld/Mods/RimRacing/About/About.xml` exists.
3. Enable Harmony and RimRacing, place Harmony before RimRacing in the mod list, then restart the game.
4. When upgrading from v0.1.0, back up your saves, move the old copy out of Mods and re-enable RimRacing. The new package ID is deltag.rimracing. Install only one copy.

### Getting started

Power a comms console and accept the FRA sponsorship to receive your first race car and three service kits. Place a free parking spot, install the car and send a driver to a local meet. You don't need to build your own circuit immediately.

For a faster introduction to professional racing, enable Quick Start under Options → Mod options → RimRacing → General **before creating a new game**. It unlocks the racing research and provides cars, licences and a championship entry.

The full gameplay guide opens by default in a new game and can be reopened from mod options. Chinese and English guides are included in the installation package.

### v0.3.0 and feedback

[v0.3.0](https://github.com/z-whan/RimRacing/releases/tag/v0.3.0) rebuilds all eight Grand Prix circuits and adds race engineers, a driver market and revenue from hosting races. [Back up your saves](INSTALL.md) before updating. See the [gameplay guide](Guides/GameplayGuide.en.md) and [build instructions](BUILD.md).

Please use [GitHub Issues](https://github.com/z-whan/RimRacing/issues) for bug reports and suggestions. For bugs, include your game and mod versions, active DLC, relevant mods and reproduction steps where possible. Screenshots and logs are welcome; remove personal information first.

Feedback about what is fun, what is confusing and what you would like to see next is equally valuable.

### Q&A (English)

<details>
<summary><strong>Q: Will this mod significantly affect normal RimWorld progression?</strong></summary>

A: The mod is designed to minimise disruption. Motorsport is an optional, independent progression path. You can manage a professional racing team, or carry on farming, mining and fighting pirates. Even if you never participate in racing, the world championship runs independently in the background.

</details>

<details>
<summary><strong>Q: I don't watch F1 and know nothing about racing. Can I still play?</strong></summary>

A: Yes. The mod includes gameplay guides in Chinese and English. AI drivers race autonomously, and you can leave tyre strategy to the AI as well. You can simply build cars and watch the colonists you trained dominate the grid.

</details>

<details>
<summary><strong>Q: Do I have to drive the cars myself?</strong></summary>

A: No. You are closer to a team principal than a driver. The simulation handles driving, defending and overtaking; you manage car development, driver training, circuit construction and race strategy.

</details>

<details>
<summary><strong>Q: Are race results randomly generated?</strong></summary>

A: No. RimRacing has its own vehicle dynamics and racing simulation. Power, aerodynamic drag, downforce, tyre wear, circuit layout, driver attributes and traffic all affect on-track performance. Results emerge from the simulation rather than being randomly assigned and then acted out by the cars.

</details>

<details>
<summary><strong>Q: Do I need to build a huge circuit before I can play?</strong></summary>

A: No. You can send colonists to local racing events on the world map. To build your own circuit, start with a preset blueprint or design one in the circuit planner.

</details>

<details>
<summary><strong>Q: Can I jump straight into professional racing without researching everything first?</strong></summary>

A: Yes. Enable Quick Start in the mod settings before creating a new game. You will receive two cars, a professional championship entry and licensed drivers, unlock all racing-related research, and play with a compressed racing calendar.

</details>

<details>
<summary><strong>Q: Can I make money from racing?</strong></summary>

A: Good results in eligible events can earn prize money. At this stage, however, racing is more of an entertainment and management activity that requires continued investment than an efficient source of income. Team finances and sponsorship are planned for future development.

</details>

<details>
<summary><strong>Q: Does a colonist's physical condition affect driving? Are bionic eyes useful?</strong></summary>

A: Yes. Consciousness, sight and manipulation all affect driving performance. Poor physical condition can make a driver ineligible to race. Augmentations may offer advantages, but installing a few bionics won't automatically turn someone into a world champion.

</details>

<details>
<summary><strong>Q: Can my colonists keep working during a race?</strong></summary>

A: Yes. Only participating drivers need to leave their regular duties. Spectators can attend voluntarily according to their recreation needs. Circuits are closed to normal traffic during events, and underground passages can be built to let colonists cross.

</details>

<details>
<summary><strong>Q: Is the mod demanding on performance?</strong></summary>

A: The mod uses an independent, lightweight racing simulation rather than making twenty cars use vanilla colonist pathfinding and behaviour systems. Multiple in-game races with twenty cars have been tested, but performance in large modpacks, very large colonies and long-running saves still needs further testing.

</details>

<details>
<summary><strong>Q: Do I need to buy any DLC?</strong></summary>

A: No. Harmony is currently the only required mod dependency. With official DLC enabled, some additional vanilla factions may have their own professional racing teams. Full compatibility across every DLC combination has not yet been tested.

</details>

<details>
<summary><strong>Q: Does it support RimWorld 1.6?</strong></summary>

A: Currently, only RimWorld 1.7 is supported. There are no plans to backport the mod at this time.

</details>

<details>
<summary><strong>Q: Can I add the mod to an existing save?</strong></summary>

A: A fresh save is recommended. Compatibility with every existing save, third-party mod combination and future major release is not guaranteed.

</details>

<details>
<summary><strong>Q: Where can I subscribe?</strong></summary>

A: Subscribe on the [Steam Workshop](https://steamcommunity.com/sharedfiles/filedetails/?id=3854605817) and enable Harmony.

</details>

<details>
<summary><strong>Q: Is this mod paid?</strong></summary>

A: No. It is free, and there are currently no plans to charge for it.

</details>

<details>
<summary><strong>Q: Hey streamer, hey streamer, what's an undercut and what's an overcut?</strong></summary>

A: An undercut means pitting before your opponent and using the extra pace of fresh tyres to get ahead once they have made their stop.

An overcut means pitting later than your opponent, using your pace while staying out or taking advantage of traffic that delays them after their stop to emerge ahead when you finally pit.

Of course, if the strategy goes wrong, either one can turn into a Ferrari Master Plan.

</details>

Thanks to GPT6.2 Astra, GPT6.2 sol, Claude opus5.5 and Gemini4 Neon for their contributions to this project.

---

## 素材署名 / Credits

- **Racing car models:** [Low Poly Formula 1](https://besho2000.itch.io/low-poly-formula1) by **besho2000**, modified and adapted for RimRacing.
- **Circuit data:** Tomislav Bacinger, MIT licence.
- **Wheel-gun audio:** [F1.BR.06.LaPistolitaaaaaaaa.wav](https://freesound.org/people/rfhache/sounds/60080/) by **rfhache**, edited for RimRacing under [CC BY 4.0](https://creativecommons.org/licenses/by/4.0/).
- **Procedural engine audio:** CC0.

完整署名及许可请见 [CREDITS.md](CREDITS.md)，本项目的使用条款见 [LICENSE](LICENSE)。 See [credits and asset licences](CREDITS.md) and the project [licence](LICENSE).

RimRacing is an independent fan-made mod for RimWorld and is not affiliated with Formula 1 or its governing bodies.
