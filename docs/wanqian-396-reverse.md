# 《万千群侠传 3.96 PC 整合版》逆向与完整移植记录

本文记录从 `万千3.96版（PC整合）.7z` 离线逆向解密全部数据并完整移植为 `mods/jyxr-wanqian` 独立主 MOD 的技术细节。

## 1. 源包结构

```text
金庸群侠传X.exe                 Unity 2017 客户端（Assembly-CSharp.dll 经 ConfuserEx 混淆）
金庸群侠传X_Data/
  Managed/Assembly-CSharp.dll   4.3 MB，v2.0.50727，i386（含 ConfuserEx 字符串池与 5 个字符串 getter）
  StreamingAssets/
    xml                         UnityWeb AssetBundle —— 内含 23 个基础版明文 TextAsset
    audios/battlebg/cgs/maps    UnityWeb AssetBundle（原版资源）
gamedata/
  install.lst                   `CRC16@base64` 3DES 清单
  modcache/wanqian.xml          MOD 元数据（明文）
  modcache/wanqian/             MOD 根：22 个加密 Scripts/*.xml、Animations/animations.xml、12 个加密 lua/*.lua 及资源
HostX/HostsX.exe                AutoHotkey 编译的 hosts 修改器（用于屏蔽联网）
```

## 2. 加密机制完整分析与脱机解密

通过反编译 `Assembly-CSharp.dll` 并还原 ConfuserEx 字符串池（225,960 字节，5 组乘法与异或字符串获取函数），完整定位了新版 Secure 格式（`!@base64(密文)#CRC32`）的密钥派生与编码逻辑（`ResourceManager` / `UserDefinedAnimationManager` / `LuaManager` / `LoadingUI`）：

### 2.1 `Scripts/*.xml`（22/22 已完整解密）

- 核心派生源 `ARR`（32 字节 UTF-8）：`MD5(wanqian.xml).ToUpper()`（固定值 `9F0825E54601AE0C6D4CBF7AE28D11DC`）。
- 实际是 **AES-192-CBC-PKCS7**（虽然 .NET 反编译看似 `RijndaelManaged`，但因密钥长度 24 字节等价 AES-192）：
  - `Key`（24 字节）：从 `ARR` 32 字节中每隔 4 字节剔除 `(i + 1) % 4 == 0` 的字节（保留 24 字节）。
  - `IV`（16 字节）：`ARR[0..16]`。
- 解密后的明文并非直接 XML，而是一层 **64 字符平假名替换 `Crypt64`** 编码：
  - 字符表 `TOKEN`：`"ぽぺぷぴぱべぶびばでづぢだぞずじざごげぐをわろれるりらよやもめむみまほへふひはのねぬになとてつちたそせすしさこけくきかおえういあ"`
  - 按标准 Base64 逆映射后去除 UTF-8 BOM 即得到完整可读 XML。
- 脱机脚本见 [`tools/wanqian-reverse/decrypt_wanqian.py`](../tools/wanqian-reverse/decrypt_wanqian.py)，已验证 22 个 XML 全部通过 `ET.fromstring` 解析。

### 2.2 `Animations/animations.xml`（已完整解密）

- 派生源为小写 `MD5(wanqian.xml).ToLower()`；
- 使用同一组 `Key`（24 字节过滤）/ `IV`（16 字节前缀）执行 AES-192-CBC-PKCS7，**无 `Crypt64` 平假名编码**，直接解出 `<user_defined_animations>`（含 115 组动画）。

### 2.3 `lua/*.lua`（12/12 已完整解密）

- `LoadingUI` 在 `CommonSettings.GET_MOD_KEY("wanqian") == 1` 时，按 `index.xml` 对 21 个非 `'0'` 的 `Scripts/*.xml` 计算大写 MD5 拼接，再用 **`JyGame.CRC32`（初值 `0xFFFFFFFF`，查表位于 `Assembly-CSharp.dll` 偏移 `0xE9B0`）** 求得 `CRC32 = 2564620839`，请求 `http://www.wxssws.com/wanqian/scripts/2564620839.htm` 获取服务器下发的 Base64，解码得到 `text3 = "9f0825e54601ae0c6d4cbf7ae28d11dc"`。
- `LuaManager` 随后拉取 `http://www.wxssws.com` 首页正文 UTF-8 并做标准 Base64，再以同一 `CRC32(0xFFFFFFFF)` 算得 `3224179375`，将 `str(3224179375) + Base64(text3).lower()` 截断至 32 字节构成 `ARR3 = "3224179375owywodi1ztu0njaxywuwyz"`；按相同规则派生 24 字节 AES-192-CBC `Key` + 16 字节 `IV`，解密后再经平假名 `Crypt64` 解码即还原全部明文 Lua 源码。
- 离线复现脚本见 [`tools/wanqian-reverse/decrypt_wanqian_lua.py`](../tools/wanqian-reverse/decrypt_wanqian_lua.py)，已对全部 12 个加密脚本（总计 15,132 行）完成 **CRC32 与 PKCS7 100% 双校验解密**：
  - `battle.lua`（7,034 行）、`AttackLogic.lua`（5,671 行）、`GameEngine.lua`（1,050 行）、`rollrole.lua`（281 行）、`buff.lua`（268 行）、`item.lua`（252 行）、`main.lua`（187 行）、`main.lua000`（187 行）、`skill.lua`（110 行）、`triggerlogic.lua`（73 行）、`AI.lua`（12 行，空桩返回 `nil`/`0`）、`test.lua`（7 行）。

## 3. 已解密数据规模与完整移植 (`mods/jyxr-wanqian`)

`mods/jyxr-wanqian` 已由纯资源附加包（`addon`）升级为独立主 MOD（`type: "game"`、`saveImpact: "structural"`、`dependencies: []`）：

| 源数据 | 数量 | 目标文件 / 兼容转换处理 |
|---|---|---|
| `roles.xml` | 1,221 | `data/characters.json`（保留第一套已装备内功避免多内功冲突） |
| `skills.xml` | 303 | `data/external-skills.json`（修复错别字音效/缺失图标、过滤 `-1` 默认占位 `targeting` 字段使 `SkillHelper` 正常回退、支持 `生命上限百分率` 等 `increase` 修饰符、规范 `buff` 参数边界） |
| `internal_skills.xml` | 99 | `data/internal-skills.json` |
| `special_skills.xml` | 92 | `data/special-skills.json` |
| `aoyis.xml` | 211 | `data/legend-skills.json`（修复缺失 `startSkill` 映射、过滤不兼容旧式 `buff` 条件与多余 `level` 字段） |
| `items.xml` | 2,115 + 1 | `data/items.json`（完整支持万千 `type=11` 道具/剧情触发 `run_story`/`万千宝剑` 装备、`type=12` 五行珠饰品、`type=13` 448 本 `NLS/NLI`（417 本不消耗、`NLS1/NLI1` 31 本一次性）门派秘籍、`测试血蓝` 对齐 `item.lua` +300/+300，并内置 `控制台密卷` 随身速查道具） |
| `battles.xml` | 811 + 21 兜底 | `data/battles.json`（补齐音乐前缀、无量/襄阳未完支线缺失战斗与我方站位 `team=1`，并将越界/重叠站位归一化到 `11x4`） |
| `maps.xml` + `maps1.xml` | 2 大地图 + 285 小地图 | `data/maps/large.json` & `small.json`（纳入 `武界之战大地图` 为 `large` 地图、修复无名地点/typo、`真无量秘洞` 48 处补全 `战` 后缀、移除 `南贤屋内` 开局前过早判定的 `story_completed('新手出生')`） |
| `shops.xml` | 92 | `data/shops.json` |
| `menpai.xml` | 27 | `data/sects.json` |
| `towers.xml` | 72 | `data/towers.json` |
| `grow_templates.xml` | 39 | `data/grow-templates.json` |
| `globaltrigger.xml` | 79 | `data/world-triggers.json`（多条件同目标触发器按 `#2..#38` 消重） |
| `resource_suggesttips.xml` | 45 | `data/game-tips.json` |
| `resource.xml` + `lua/*.lua` | 2,162 资源 / 189 Buff / 593 天赋 | `data/resources.json` / `buffs.json` / `talents.json`（继承 `jyxr-base` 结构化 `affixes`、全量补齐 115 个 Lua 动态 Buff 至 189 个、按 `AttackLogic.lua` 校准 48 个核心攻防天赋、`刚柔并济` 映射为 `绝户虎爪手`） |
| `storys.xml` / `CG` / `PY` + `rollrole.lua` | 5,830 段 + 开局建角 | `data/stories/starting-quiz.story` / `storys.story` / `storysCG.story` / `storysPY.story`（1:1 移植开局答题/选模/改名/选头像/摇属性、117 处 `add_in_box` 直投跨周目箱、展开 194 处 `hecheng` 合成为 DSL 分支、清理残余降级跳转） |
| 美术与音频资产 | 2,404 文件 | `assets/`（整合万千独有资源 + 继承所需底包资产 + 生成 `ui/black.png`，并通过大小写校验） |

## 4. 扩展机制全量补齐与深度回归审计

在基础数据跑通后，针对原版《万千群侠传 3.96》缺失/降级的扩展机制完成了深度补齐与全量引擎级校验：

- **593 个天赋全量生效（0 空壳）**：校正 58 个被万千改数值/重做机制的基础天赋，并为全部 445 个万千新增天赋（含 8-10 级顶配稀有天赋、减伤/免死/真气盾/反伤/连击/控场/清 CD/光环/门派与内功专精）补齐真实 `affixes`。
- **54 个 Buff 全部实装**：补齐 `冥想`、`剧毒`、`回气`、`回风`、`生命恢复`、`睡眠`（扣怒+受击双倍惊醒）、`石化`（停动+半伤+受击碎石）、`诅咒` 8 个空壳 Buff，并丰富 13 个万千专属 Buff 的复合效果。
- **92 个特技全部实装**：为 65 个万千新增特技（含 `我要开音响了`、`赛亚人状态`、`大宝剑之力`、`笑傲江湖`、`火枪术`、`拔剑术`、`天罡/地煞/逆转系列`、`如沐春风` 等）补齐真实 `effects`、`buffs`、`intent` 与台词。
- **311 件空壳道具全面复活**：修复 32 个 `type=8` 天关合成碎片、3 件新手神装（`万千宝剑/宝衣/宝鞋`）、4 个称号道具（`拳霸/剑仙/刀魔/兵圣`）、99 张模型换装卡（原生 `set_model`）、167 张头像切换卡（原生 `set_portrait`）及 6 件功能道具（`天赋洗练书`、`万千铸魂石【武/气/奥】`、`万千嗑药器`、`属性测试器`）。
- **17 项定制 UI 玩法与词条池落地**：将 `血炼装备`、`终极强化装备`、`万千大宝剑强化`、`天赋洗练`、`外/内/奥义洗练`、`灵珠返还元神`、`队友全部召回`、`离线单机福利兑换台` 全部改写为可玩的互动 DSL 流程；`一键存/取` 与背包整理接通引擎原生跨周目储物箱 `chest()`；同步 `item_triggers.xml` 8-10 级词条权重与 10 大顶配稀有天赋池至 `random-affix-tables.json`。
- **引擎层扩展、115 套自定义动画、五槽装备与动态结算全量落盘**：
  - **115 套自定义动画完整导入**：升级 `tools/wanqian-reverse/import_wanqian_animations.py`（精确还原 Unity `Sprite.Create` 左下角枢轴公式与每帧 `scale` 轨道，映射 `stand->idle`、`beattack->hit`、技能特效 `default`），适配 `BattleUnitView` 在 `AnimationSlot` 上执行朝向翻转以避免覆写帧缩放，已导入全部 110 套角色战斗动画 + 5 套五行光环特效（2,234 帧 PNG），并恢复 51 名角色、95 张模型卡片及 28 条造型剧情的原生自定义模型。
  - **34 条奥义 `buff`（含等级）前置条件全量启用**：扩展 `RequiredBuffLegendConditionDefinition(TargetId, Level)`、`LegendSkillResolver` 与 `BattleEngine.Actions` 实时 Buff 等级字典校验；补齐 20 个万千架势/形态 Buff（`buffs.json` 总计 74 个），串联对应特技、天赋与外功的施加链路，重新启用全部 34 条奥义的 Buff 条件。
  - **五槽装备系统（第四槽五行珠 `Book` + 第五槽独立称号 `Title`）**：扩展 `EquipmentSlotType`、角色装备界面 `CharacterEquipmentTab` / `equipment_tab.tscn`（原生接入 `zbk_jingshu.png` 并自适应显隐扩展槽）、洗练服务（支持五行珠洗练）与 `item-tags.json` 筛选；55 件 `type=12` 五行珠独立迁入 `book` 槽，4 件称号（`拳霸/剑仙/刀魔/兵圣`）升级为可穿戴切换的 `title` 称号装备。
  - **战斗动态银两公式与练功模式**：`BattleDefinition` 新增 `SetMoneyFormula` 与 `TrainingMode`，实现 `BattleMoneyFormulaEvaluator` 并在 `OrdinaryBattleVictorySettlementCalculator` / `BattleSettlementService` 中接入 213 场战斗的 `100+$MONEY$*(1+($ROUND$*0.1))` 结算公式；`练级木头人` 启用 `trainingMode: true`，战斗结束自动保留全部武学/人物经验并恢复队伍状态。

## 5. 基于 12 个解密 Lua 源码的原生机制全量还原（Phase 1 - 3）

在 12 份服务端加密 `lua/*.lua` 全部解出明文后，对照真实源码分三阶段彻底消除了原先的盲猜近似与剧情降级：

- **Phase 1：开局建角、`addInBox` 直投跨周目箱与剧情残余修复**
  - 按 `rollrole.lua` 1:1 编写 `mods/jyxr-wanqian/data/stories/starting-quiz.story`（`音乐.七秀`、`地图.桃花岛`、6666 银两与 5 件初始道具、7 道万千特色问答、5 套开局自定义建模、难度与无悔选择、周目奖励与试炼之地奖励、改名 `烟雨随风`、选头像、摇属性、`jump 新手出生`），`game-config.json` 将 `initialStorySegmentId` 设为 `开局答题` 并把 `ROLLROLE_HeadList` 24 张开局头像置顶。
  - 在 `StoryState` / `StoryStateRecord` 新增向后兼容的 `CompletedStoryCounts` 计数持久化，在 `GameExpressionEnvironment` 注册 `story_completed_count` 与 `should_finish_more_than`，恢复 `storys.story` 全部 4 处 `should_finish_more_than` 判定。
  - 在 `ChestService` 新增 `AddInBox(itemId, upgradeToItemId)`（支持单参去重直投与双参 `旧#新` 升级替换）并暴露 `[StoryCommand("add_in_box", "add_to_chest")]`，将 `storys.story`（79 处）与 `storysCG.story`（38 处）共计 **117 处 `addInBox`** 全部升级为跨周目箱直投。
  - 修正 `MINUS_MAXPOINTS`（六维各 `-7` 替代 `scale_stats 0.3`），恢复 `仪琳8 -> 仪琳8五岳` 与 `丐帮弟兄1 -> 丐帮不练` 分支，并清理 `storys.story` / `storysPY.story` 全部 13 处冗余注释跳转。
- **Phase 2：`main.lua` 全局规则、`WanqianLuaCombatRules` 战斗内核与 189 Buff 校准**
  - 按 `main.lua` 同步 `mods/jyxr-wanqian/data/game-config.json` 全局参数（`roundEnemyAttackAddRatio = 0.0`、`roundEnemyDefenceAddRatio = 0.0`、`defaultMaxBattleSpTime = 3999`、`chestBaseCapacity = 48`、`chestPerRoundCapacity = 16`、`maxExternalSkillCount = 6`、`maxInternalSkillCount = 4`、`maxAttribute = 500`、`maxHpMpPerRound = 1730`、`ignoreSkillBookLevelLimit = true`、难度残章爆率与真龙奖励池、`randomBattleMusics` 与 `enemyRandomTalentIds`）。
  - 验证全部 448 本 `NLS/NLI/NLS1/NLI1` 秘籍消耗标记（417 本不消耗 / 31 本一次性）及外 6 内 4 上限语义，并将 `测试血蓝` 修正为 `type: "booster"`（+300 血 / +300 蓝，对齐 `item.lua`）。
  - 新增 `src/Game.Core/Battle/WanqianLuaCombatRules.cs` 并接入 `BattleSkillTargeting`、`BattleEngine.Effects` 与 `BattleDamageResolver`：完整落地 `skill.lua` 36 条射程修饰（并去除 `talents.json` 5 处重复 `skill_targeting_modifier` 避免叠加）、`buff.lua` 14 条周期结算（含可重入 `state.BeginCommand()`）、`AttackLogic.lua`（`AttackLogic_extendTalents3`）伤害倍率/免伤/暴击/免暴公式，以及 `battle.lua`（`BATTLE_Die`）全套免死复活概率链与 `风之斩` 击杀集气。
  - `mods/jyxr-wanqian/data/buffs.json` 由 74 个扩充至 **189 个 Buff**（补齐全部 115 个 Lua 动态 Buff，并移除已交由 `WanqianLuaCombatRules` 接管的 3 个重复周期回复词条），按 `AttackLogic.lua` 校准 48 个核心万千攻防天赋数值。
- **Phase 3：`GameEngine.lua` 原生动态 UI、新手引导追踪与表达式函数**
  - 新增 `src/Game.Application/WanqianCustomUiService.cs` 并接入 `GameSession` 与 `StoryCommandLibraries`，暴露 9 个动态交互命令：`blood_refine`（血炼装备词条进化）、`directed_refine`（外功/内功/奥义分槽定向洗练）、`wash_talent`（全天赋池动态洗练）、`batch_eat_pills`（动态筛选批量嗑药）、`recall_party`（全离队队友动态召回）、`decompose_equipment`（装备分解）、`pack_bag_item` / `unpack_bag_item`（大背包压缩打包/解包）、`newbie_guide`（`newbie.xml` 6 项新手任务进度面板与地图定位指引）。
  - 将 `storys.story` 中 11 处原折中菜单段落（`血炼装备二`、`终极强化装备二`、`万千大宝剑强化二`、`tianfuxilian`、`外/内/奥义洗练重置`、`我要嗑药了`、`队友全部召回`、`开始打包物品啦`、`万千大背包解压背包`）全部升级为原生动态指令，并新增 `# 新手引导追踪` 入口。
  - 按 `triggerlogic.lua` 在 `GameExpressionEnvironment` 注册 4 个表达式函数：`have_item_in_box`、`in_box_count`、`is_zhujue_name`、`has_nick`。
  - 核查 PC 整合原包确认包含 **0 个视频文件**（`.mp4/.ogv/.webm/.mov/.avi/.mkv/.m4v`），2 处 `VIDEO` 文本旁白属源包资源缺失；`武道大会暂未开放` 为原版联网服占位；`Pet.cs` 在 `roles.xml` 中无任何角色挂载 `pet` 属性。
- **Phase 3.5：战斗结算、开战天赋、小游戏奖励、战斗道具与碎片合成收尾**
  - 按 `battle.lua`（`BATTLE_EndBattle`）在 `GameConfig` 与 `BattleSettlementService` 实装 `BattleVictoryExpMultiplier = 4.0`（胜场经验 ×4）及 `BattleVictoryBonusOverrides`（`天关.方圆的宝库一/二/三` 额外银两、5–10 元宝与 `九天造化丹`）。
  - 按 `battle.lua`（`BATTLE_BeforeInitBattle`）在 `WanqianLuaCombatRules.ApplyWushenCrazyTalents` 与 `ProceduralBattleCharacterFactory` 实装疯狂难度下 `武神之躯` 开战随机附加 4 组额外天赋。
  - 按 `main.lua`（`DodgeAward` / `WhacAMoleAward`）为 `GameConfig` 与 `MiniGameService` 接入可配置的万千 7 档轻功躲避奖励（含 30 秒 `万千大金砖`）与 5 项打地鼠奖励池（含 `万千铸魂石碎片`、`血刀`）。
  - 按 `item.lua`（`ITEM_OnItemResultRun`）新增 `force_battle_defeat`、`clear_all_buffs`、`yaowang_enemy_heal` 战斗道具效果，并将 `白日飞升丸` 还原为真正的 `force_battle_defeat` 立即战败。
  - 按 `GameEngine.lua` 新增 `craft_fragment`（碎片合成）与 `jianghu_status` / `wanqian_status`（万千 3.96 江湖状态档案）命令，并更新控制台 `help` 速查列表。
- **Phase 3.6：新手任务闭环与全库同类剧情/地图/触发器断链修复**
  - 修复 `maps/small.json` 全部 9 处因 `in_newbie_task` 退化为 `"when": "false"` 的新手任务地图事件（洛阳商店/小孩、衡阳黑老大、南贤居南贤 6 项）及 `storysPY.story` 缺失的 6 处 `newbie.xml` 完成自动 `jump` 回调，并兼容老存档自购 5 颗 `小还丹` 后回南贤居直接交任务，彻底打通「买药 → 复命 → 教训小孩/黑老大 → 复命 → 门派选择」闭环。
  - 修复 `storys.story` 中 `队友令牌出松鼠旅馆` 与 `判断作弊1` 因 `in_bag` 误转为重复 `item_count` 导致正常持 1 块 `武轮之令【2020专属】`/`万千之魂【2020专属】` 必触发 `判断作弊2` 强制结束游戏的严重误判（改为背包+箱子同时持有 `item_count >= 1 and in_box_count >= 1`）。
  - 修复 `maps/small.json` 中 `西夏酒楼 / 贾飞` 前置条件拼写错（`金盆洗手大会.悲戚` -> `金盆洗手.悲戚`）、`真无量秘洞`/`真真无量秘洞` 全部 18 处高周目 BOSS 门控漏写 `胜` 后缀、`无量山洞 / 五岳无量人` 重复死条件与 `时光襄阳北森 / 这是出口` 遮蔽事件。
  - 修复 `world-triggers.json` 的 42 周目 `武界已通证明#38` 断链（`四十二周目五岳无量人1` -> `四十二周目轮回至尊42周1`）、`storys.story`/`storysPY.story` 4 处越界幽灵数字选项（`- 3`/`- 4`）以及 `系统_领奖2024` 缺失物品名（`万千之魂【2024专属】` -> `万千大宝剑之魂【2024专属】`）。
- **Phase 4：全部 5 大深度战斗 Lua 钩子（11,935 行）全量原生编译至 NativeAOT C#（12/12 Lua 100% 实装）**
  - 在 `src/Game.Core/Battle/WanqianLua/` 构建零反射、NativeAOT 安全的 `LuaVal` + `WanqianLuaBattleRuntime` 代理层，1:1 映射 `SpritesTable`、`ModTalents[0..60]`、`Attributes`/`AttributesFinal`、`Addbuff3`/`DeleteBuff`、`SetPos`、重入限深 `:Attack(...)`、`summoningMagic` 动态召唤、`resurrectionRole` 复活、`SetCD`、`duoduangongji` 多段打击、彩字飘字与台词气泡。
  - 将原版 `AttackLogic.lua` 与 `battle.lua` 全部 5 大深度战斗钩子函数逐行编译为原生 C#（共 17,217 行：`AttackLogic_extendSpecialSkill`、`AttackLogic_extendTalents`、`AttackLogic_extendTalents2`、`BATTLE_BeforeRoleAction`、`BATTLE_AfterSkillAnimation`、`BATTLE_BeforeSkillAnimation`），通过 `enableWanqianLuaCombatHooks: true` 隔离门控接入 `BattleEngine`（`jyxr-base` 零影响）。
  - 对齐去重：剥离 `mods/jyxr-wanqian/data/talents.json` 中 312 个已由编译 Lua 原生接管的万千天赋的 438 条旧近似 `hook` 词条与 `buffs.json` 中 15 个万千 Buff 的 15 条重复 `hook` 词条，杜绝静态近似与原生 Lua 双重叠加，同时保留全部 `stat_modifier`/`trait`/基础词条。

## 6. 验证

- `dotnet test engine-free-rpg.slnx`（1,140/1,140 通过：`Game.Expressions.Tests` 42/42 + `Game.Tests` 1,098/1,098，完整覆盖开局 `rollrole` 流程、新手引导全链与旧档兼容、117 处 `add_in_box`、`should_finish_more_than`、593 天赋/189 Buff/92 特技/311 道具/832 战斗/115 套自定义动画/34 条奥义 Buff 等级条件/5 槽装备存取档/213 场动态银两与练功模式、4 倍胜场经验与方圆宝库掉落、`武神之躯` 疯狂四天赋、轻功/点穴万千奖励表、`白日飞升丸` 强制战败/清 Buff/药王增益、`WanqianLuaCombatRules` 与全量 11,935 行编译态 `WanqianLuaCombatEngine`（5 大深度战斗钩子实测），以及 `WanqianCustomUiService` 全套动态 UI、`craft_fragment`、`wanqian_status`、`newbie_guide` 与全库剧情/地图/触发器完整性校验）
- `dotnet build src/Game.Godot/engine-free-rpg.csproj`
- `tools/ValidateGodotScriptUids.ps1` 与 `tools/CheckAssetCaseSensitivity.ps1`
