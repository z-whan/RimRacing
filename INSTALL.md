# Installing RimRacing / 安装 RimRacing

Extract the RimRacing folder into RimWorld/Mods. Check that Mods/RimRacing/About/About.xml exists. Enable Harmony for RimWorld 1.7, enable RimRacing after Harmony, and restart the game. Open Options → Mod options → RimRacing → General to read the gameplay guide.

将压缩包内的 RimRacing 文件夹解压至 RimWorld/Mods，确认 Mods/RimRacing/About/About.xml 存在。在模组列表中启用对应 RimWorld 1.7 的 Harmony，将 RimRacing 排在 Harmony 后，重启游戏。在「模组选项 → RimRacing → 常规」可打开玩法介绍。

### 实验性 3D / Experimental 3D

可选。按 Harmony → IsoRim Waylith → RimRacing 的顺序启用并重启。在 IsoRim 中开启 3D 和模型，左键点击比赛中的赛车，在屏幕上方选择「驾驶舱」「T-Cam」或「跟车」。点「退出」回到地图。原生截图模式会隐藏车载按钮，排名塔可以单独关闭或拖动。未启用 IsoRim 时仍用原有 2D 画面。

「模组设置 → RimRacing → 显示」中，拟真表显车速默认开启。仅车速读数按 3 倍显示，关闭后显示模拟车速。实际运动、赛道距离、里程与计时均不变。

For 3D, enable Harmony → IsoRim Waylith → RimRacing and restart. Enable 3D and models in IsoRim. Left-click a racing car and choose Cockpit, T-Cam or Chase at the top of the screen. Use the exit button to return to the map. Screenshot mode hides the onboard controls. You can close or drag the standings window separately. Without IsoRim the game keeps the usual 2D view.

Display → Realistic speedometer defaults to 3× speed on instruments. Switch it off to read simulated speed. Performance, distance, mileage and race timing are unaffected.

赛车工作室可为车队或单车选择哑光、缎面、亮面。旧涂装默认哑光。保留安装包的 Shaders 目录。IsoRim 的动态漆面高光在 API 82 验收，需要 API 62 起提供的车模着色器接口。

Car Studio offers matte, satin and gloss for a team or a single car. Existing liveries default to matte. Keep the Shaders directories. Moving highlights in IsoRim were tested on API 82 and use the figure shader contract introduced in API 62.

### 赛事报与对话 / Racing Press and conversation

在「车队管理 → 车队经营 → FRA 年报馆」按存档选择订阅。默认订阅并接收通知。静默订阅保留每期年报。不订阅会立即删除旧刊，只留最近一期。重新订阅不复原旧刊，比赛历史和荣誉不受影响。

Choose a subscription for each save in Team management → Team operations → FRA annuals. Alerts are on by default. Silent subscriptions keep every issue. Unsubscribing immediately deletes all but the latest annual. Renewing does not restore deleted volumes. Race records and honours remain intact.

赛事报不需要 RimTalk。如已启用兼容版本，可在模组选项的常规页单独开启联动。默认关闭。开启后，人物近期名次、参赛车手身份、性格与亲友关系可能发送给你的 RimTalk 服务商。

Racing Press works without RimTalk. With a compatible version installed and active, you can separately opt in under Mod options → RimRacing → General. This is off by default. Recent results, driver roles, traits and family ties may reach the provider configured in RimTalk.

### 更新 / Updating

退出游戏，备份原存档。请从干净的新文件夹安装，避免混用旧版 DLL 或旧涂装文件。只启用一个 RimRacing 副本，避免本地版和工坊版同时加载。新版玩法介绍首次进入时显示一次。原有存档可继续使用，先对照赛历、阵容和在途人员，再另存为新文件。若遇到无法核验的赛事，保留原档和日志。赛事中止不会按中途排名结算。

Exit the game and back up your saves. Install into a fresh folder to avoid mixing in older DLLs and livery files. Enable only one copy of RimRacing. An updated guide appears once when you start or load a game. You can continue existing colonies. Check the calendar, line-up and travelling drivers, then save to a new slot. Keep the original save and game log if a race cannot be verified. An aborted race does not award points based on provisional positions.

本版保留已付合同与预签、永久研发、现有赛车和已记录的赛果。读取旧档不会立即重排车手。原有六名自由车手从下一次正常换季起每季两人加入共用市场，以后可能加入其他车队或退役。旧记录没有注明的投资方可能显示为未知。

This build keeps paid contracts and advance bookings, permanent research, existing cars and recorded results. Loading a save keeps the current line-up. Two of the six original free agents join the shared market at each of the next three regular season changes. They may later sign elsewhere or retire. Older records may show an unknown owner if the save did not record one.

[Asset credits / 素材署名](CREDITS.md)

### 跨平台迁移 / Changing platforms

先备份存档。进行中的旧版周末请在原系统用本版加载，确认赛道、排位和阵容后另存，再复制到新系统。旧格式无法区分环境差异与真实改动，切勿覆盖唯一原档。

Keep a backup. For an active legacy weekend, load with this build on the original system, check the course, grid and entries, then save to a new slot before transferring. Old signatures can fail on a different runtime. Subsequent race results can vary across platforms.
