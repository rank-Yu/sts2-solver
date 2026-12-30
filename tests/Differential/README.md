# 原版战斗差分宿主

在普通 .NET 进程里初始化原版战斗，核对导入、规则、搜索配置与动作结果。不包含局外的地图、奖励或商店执行。每项检查证明什么、不证明什么，见 [测试与验证](../../docs/testing.md#7-差分宿主)；本文是命令清单。

## 准备

需要本机游戏安装目录，至少包含 `sts2.dll`、`GodotSharp.dll`、`0Harmony.dll`。路径写在本目录下被 git 忽略的 `local.props` 里，模板是 `local.props.example`；`local.props` 不要提交。

```bash
dotnet build tests/Differential/Differential.csproj -c Release
```

产物在 `artifacts/bin/Differential/release/Differential.dll`。构建不会把游戏文件复制进仓库。

## 建根与参考转储

```bash
dotnet artifacts/bin/Differential/release/Differential.dll --root kg2-b-stomp --out .local/differential/out
dotnet artifacts/bin/Differential/release/Differential.dll --all --jobs 8 --out .local/differential/out
dotnet artifacts/bin/Differential/release/Differential.dll --compare-only .local/differential/out <参考转储目录>
```

每个根一个子进程，避免游戏静态状态跨根污染；`--jobs` 取 1 到 8。`--compare-only <new> <ref>` 逐根比较转储并打印第一处差异。参考转储不在仓库里，由 CombatSolver `flash/m0` 的 `fe428fca`（给 M0 离线宿主加了同一份 `NativeStateDump`）生成。

## 导入、规则与评估配置

```bash
dotnet artifacts/bin/Differential/release/Differential.dll --root kg2-b-stomp --import-compare
dotnet artifacts/bin/Differential/release/Differential.dll --all --jobs 8 --import-compare
dotnet artifacts/bin/Differential/release/Differential.dll --all --jobs 8 --import-compare --compiled-rules
dotnet artifacts/bin/Differential/release/Differential.dll --root kg2-b-stomp --rules-compare
dotnet artifacts/bin/Differential/release/Differential.dll --all --jobs 8 --rules-compare
dotnet artifacts/bin/Differential/release/Differential.dll --rules-table-check
dotnet artifacts/bin/Differential/release/Differential.dll --root kg2-b-stomp --config-compare
dotnet artifacts/bin/Differential/release/Differential.dll --all --jobs 8 --config-compare
dotnet artifacts/bin/Differential/release/Differential.dll --import-negative
```

- `--import-compare`：建原生状态、导入 `Battle`，与 `d1/<root>/golden.br` 的期望 `BATL` 逐字节比较；`--compiled-rules` 改用 `RulesCompiler.Compile` 的输出，而不是解码冻结的规则对象。
- `--rules-compare`：比较 `RulesCodec.Encode` 的结果与冻结规则对象。
- `--rules-table-check`：检查风险表覆盖所有已注册内容，且所有表项都属于当前原生内容；单独列出未映射的原生 id。
- `--config-compare`：比较重组的请求与 `config.br`，并检查 `scoreHash`、`boundHash`。
- `--import-negative`：验证私有字段缺失、未认领状态、第三方内容和必需回血变量缺失的拒绝；用原生 History 检查 0、255、256、65535 次命中可导入，65536 次明确拒绝。

## 原生效果定点对照

胖地精用例比较原版金币比例与求解器的保钱目标，同时检验从逃跑后的状态重新开始搜索。两组用药用例都要求本回合击杀，并用禁药搜索验证药水是胜利所必需的。

```bash
dotnet artifacts/bin/Differential/release/Differential.dll --native-effect-check tests/Differential/fixtures/draw-offclass-shoot.json end
dotnet artifacts/bin/Differential/release/Differential.dll --native-effect-check tests/Differential/fixtures/juggling-sown-bash.json play:0:255 play:0:2 play:0:2 play:0:2
dotnet artifacts/bin/Differential/release/Differential.dll --native-effect-check tests/Differential/fixtures/accelerant-steam-eruption.json end
dotnet artifacts/bin/Differential/release/Differential.dll --native-effect-check tests/Differential/fixtures/potion-same-slot-refill.json potion-ledger:0:0 potion:0:255 potion-ledger:1:8 potion:1:255 bottle:0:FLEX_POTION potion-ledger:2:16 potion:0:255 potion-ledger:3:16
dotnet artifacts/bin/Differential/release/Differential.dll --native-effect-check tests/Differential/fixtures/deathbringer-gremlin-reinforcements.json play:0:255
dotnet artifacts/bin/Differential/release/Differential.dll --native-effect-check tests/Differential/fixtures/daily-murderous-reinforcements.json daily:MURDEROUS play:0:2 recapture end
dotnet artifacts/bin/Differential/release/Differential.dll --native-effect-check tests/Differential/fixtures/fat-gremlin-reward.json hp-loss-clamp gremlin-gold:100 play:0:2 end end gremlin-gold:50
dotnet artifacts/bin/Differential/release/Differential.dll --native-effect-check tests/Differential/fixtures/fat-gremlin-reward.json gremlin-gold:100 end play:0:2 end end gremlin-gold:0
dotnet artifacts/bin/Differential/release/Differential.dll --native-effect-check tests/Differential/fixtures/smart-cheaper.json potion-win:POTION_SHAPED_ROCK
dotnet artifacts/bin/Differential/release/Differential.dll --native-effect-check tests/Differential/fixtures/smart-generated.json potion-win:ENTROPIC_BREW,FIRE_POTION
```

对非终局用例直接指定动作，逐步比较内核回放与原生动作的完整稳定状态，避免依赖搜索器是否选中待测牌：

```bash
dotnet artifacts/bin/Differential/release/Differential.dll --native-effect-check \
  tests/Differential/fixtures/cross-character-arrow.json \
  generate:HOBBLING_SHOT generate:HOBBLING_SHOT play:1:2 generate:HOBBLING_SHOT
dotnet artifacts/bin/Differential/release/Differential.dll --native-effect-check \
  tests/Differential/fixtures/cross-character-arrow.json replace:HOBBLING_SHOT play:0:2
dotnet artifacts/bin/Differential/release/Differential.dll --native-effect-check \
  tests/Differential/fixtures/cross-character-arrow.json transform:HOBBLING_SHOT play:0:2
```

请求使用现有 `OfflineRequest` 格式。`play:<手牌下标>:<目标owner>[:选择位集]` 执行指定出牌，首个敌人 owner 为 2，无目标为 255；`end` 结束回合。`generate:<牌id>`、`replace:<牌id>`、`transform:<牌id>` 分别对照生成、单张替换和批量变牌入口（变牌选中首张手牌），核对原生箭槽数和每个槽的状态，再导入新根继续检查后续动作。箭槽检查覆盖首次获得、已有箭槽不重复增加，以及射出的箭不被重新创建。回归输入见 [跨角色箭槽场景](fixtures/cross-character-arrow.json)。

拇指夹的定点回归覆盖单段、多段、随机与群体目标、零次命中、奥斯提和箭矢。每一步核对完整原生稳定状态及随机流：

```bash
dotnet artifacts/bin/Differential/release/Differential.dll --native-effect-check tests/Differential/fixtures/thumbscrew-attacks.json play:0:2 play:0:2 play:0:255 play:0:2
dotnet artifacts/bin/Differential/release/Differential.dll --native-effect-check tests/Differential/fixtures/thumbscrew-area-random.json play:0:255 play:0:255 end
dotnet artifacts/bin/Differential/release/Differential.dll --native-effect-check tests/Differential/fixtures/thumbscrew-osty.json play:0:2 play:0:2 play:0:2 end
dotnet artifacts/bin/Differential/release/Differential.dll --native-effect-check tests/Differential/fixtures/thumbscrew-arrows.json play:0:2 play:0:2 end
dotnet artifacts/bin/Differential/release/Differential.dll --native-effect-check tests/Differential/fixtures/thumbscrew-x2.json play:0:255 end
```

## 伸展与遗物回归

v0.113.1 的伸展同时识别牌本身与灵巧附魔提供的格挡；出牌结束时只消耗本次出牌开始前的层数。定点对照覆盖无旋律牌组、Ki Hop、牌本体和附魔各获得格挡、重放以及格挡被压到零：

```bash
dotnet artifacts/bin/Differential/release/Differential.dll --native-effect-check tests/Differential/fixtures/v1131-stretch-adroit.json play:0:2 play:0:255
dotnet artifacts/bin/Differential/release/Differential.dll --native-effect-check tests/Differential/fixtures/v1131-stretch-adroit-ki-hop.json play:0:2 play:0:255
dotnet artifacts/bin/Differential/release/Differential.dll --native-effect-check tests/Differential/fixtures/v1131-stretch-adroit-block.json play:0:255 play:0:255
dotnet artifacts/bin/Differential/release/Differential.dll --native-effect-check tests/Differential/fixtures/v1131-stretch-adroit-replay.json play:0:255 play:0:255 play:0:255
dotnet artifacts/bin/Differential/release/Differential.dll --native-effect-check tests/Differential/fixtures/v1131-stretch-zero-block.json play:0:255 play:0:255
```

讲述者在玩家回合末增加瞄准，开局效果由原版建立后导入；黑曜石钳子在弃牌前按手牌数对随机可命中敌人造成非强化伤害。以下用例核对开局、连续回合、目标随机流和空手牌：

```bash
dotnet artifacts/bin/Differential/release/Differential.dll --native-effect-check tests/Differential/fixtures/v1131-storyteller.json end end
dotnet artifacts/bin/Differential/release/Differential.dll --native-effect-check tests/Differential/fixtures/v1131-storyteller-opening.json end end
dotnet artifacts/bin/Differential/release/Differential.dll --native-effect-check tests/Differential/fixtures/v1131-obsidian-vice.json end end
dotnet artifacts/bin/Differential/release/Differential.dll --native-effect-check tests/Differential/fixtures/v1131-obsidian-vice-empty.json end
```

## 精英房遗物导入

TormentousCollar 和 BoomingConch 的精英房标志在共享遗物清单和战斗导入中保持一致。用真实精英遭遇与普通遭遇分别验证建根、出牌和跨回合重导入：

```bash
dotnet artifacts/bin/Differential/release/Differential.dll --native-effect-check tests/Differential/fixtures/relic-room-collar-elite.json play:0:255 end end
dotnet artifacts/bin/Differential/release/Differential.dll --native-effect-check tests/Differential/fixtures/relic-room-conch-elite.json play:0:255 end end
dotnet artifacts/bin/Differential/release/Differential.dll --native-effect-check tests/Differential/fixtures/relic-room-collar-monster.json play:0:255 end end
dotnet artifacts/bin/Differential/release/Differential.dll --native-effect-check tests/Differential/fixtures/relic-room-conch-monster.json play:0:255 end end
```

## 用药时机与遗物

以下用例核对第二回合用药获得临时力量，以及先让燃烧获得的力量触发头盔翻倍、再喝力量药、鱼油或玛扎雷斯的馈赠的结算。搜索回归在 KernelChecks 中验证这些后续回合的用药路线能被找到，并覆盖已熔化遗物。

```bash
dotnet artifacts/bin/Differential/release/Differential.dll --native-effect-check tests/Differential/fixtures/potion-timing-reptile.json end potion:0:255 play:0:2
dotnet artifacts/bin/Differential/release/Differential.dll --native-effect-check tests/Differential/fixtures/potion-timing-helmet.json play:0:255 end potion:0:255 play:0:2
dotnet artifacts/bin/Differential/release/Differential.dll --native-effect-check tests/Differential/fixtures/potion-timing-helmet-fysh.json play:0:255 end potion:0:255 play:0:2
dotnet artifacts/bin/Differential/release/Differential.dll --native-effect-check tests/Differential/fixtures/potion-timing-helmet-ritual.json play:0:255 end potion:0:255 end play:0:2
```

## 恐惧开战与多实例炸弹回归

[灵魂鱼领域开局](fixtures/dread-soul-fysh-start.json)保留原版开局，并通过正式控制器执行整场战斗。必须使用游戏宿主：控制器在领域生成 Beckon 之前编译规则，离线宿主从可出牌状态编译规则不能检出此遗漏。

```bash
tools/testing/run-headless.sh --instance dread-soul-fysh-start \
  --request tests/Differential/fixtures/dread-soul-fysh-start.json \
  --game-root <游戏目录> --ritsu-root <RitsuLib目录> \
  --results .local/dread-soul-fysh-start --cleanup-instance-on-exit
```

[多实例炸弹](fixtures/bomb-instances.json)在三个不同倒计时、伤害的炸弹之间插入力量，逐回合核对原版状态。验证移除前一个炸弹后，后续实例各结算一次，且只移除到期的实例。

```bash
dotnet artifacts/bin/Differential/release/Differential.dll --native-effect-check \
  tests/Differential/fixtures/bomb-instances.json end end end
```

## 动态目标、敌方再生与窥视选牌

[狠揍与君王之剑](fixtures/beat-down-seeking-edge.json)及[狠揍与小刀](fixtures/beat-down-fan-of-knives.json)先打出改变目标类型的能力牌，再由狠揍自动出牌，核对完整状态和随机流；[再生与灾厄](fixtures/enemy-regen-before-doom.json)验证敌方先回血再判定灾厄击杀。

```bash
dotnet artifacts/bin/Differential/release/Differential.dll --native-effect-check tests/Differential/fixtures/beat-down-seeking-edge.json play:0:255 play:0:255
dotnet artifacts/bin/Differential/release/Differential.dll --native-effect-check tests/Differential/fixtures/beat-down-fan-of-knives.json play:0:255 play:0:255
dotnet artifacts/bin/Differential/release/Differential.dll --native-effect-check tests/Differential/fixtures/enemy-regen-before-doom.json end
```

[窥视后的手牌选择](fixtures/choice-handoff-hand-peek.json)在原生手牌选择页打开战场窥视，再走生产选牌入口，检查窥视输入门关闭、所选牌正确及后续独立选牌仍可完成。使用测试版 Mod 的游戏宿主：

```bash
tools/testing/run-headless.sh --instance choice-handoff-hand-peek \
  --request tests/Differential/fixtures/choice-handoff-hand-peek.json \
  --game-root <游戏目录> --ritsu-root <RitsuLib目录> \
  --results .local/choice-handoff-hand-peek --cleanup-instance-on-exit
```

## 撕裂与嵌套自动出牌

[撕裂嵌套出牌](fixtures/rupture-nested-autoplay.json)先打出撕裂与 Hellraiser，再由 Offering 扣血、抽牌并触发打击自动出牌。逐步核对力量结算和自动打击伤害，确保外层扣血收益保留到外层牌结束。

```bash
dotnet artifacts/bin/Differential/release/Differential.dll --native-effect-check tests/Differential/fixtures/rupture-nested-autoplay.json play:0:255 play:0:255 play:0:255
```

## 零充能球槽与随机流

[混沌零球槽](fixtures/chaos-zero-orb-slots.json)先用 Bulk Up 移除全部球槽，打出升级混沌，再恢复球槽继续打出混沌。核对没有球槽时仍进行每次随机选球，以及恢复球槽后的种类和随机流。

```bash
dotnet artifacts/bin/Differential/release/Differential.dll --native-effect-check tests/Differential/fixtures/chaos-zero-orb-slots.json play:0:255 play:0:255 play:0:255 play:0:255 play:0:255 play:0:255
```

## 减费超过基础费用

[忧郁负局部费用](fixtures/melancholy-negative-local-cost.json)反复召唤、献祭奥斯提，使忧郁累计减费超过基础费用，再打出 Borrowed Time 加费；最后出牌核对能量与消耗计数。局部减费与全局加费全部结算后才把最终费用截到零。

```bash
dotnet artifacts/bin/Differential/release/Differential.dll --native-effect-check tests/Differential/fixtures/melancholy-negative-local-cost.json play:0:255 play:0:255 play:0:255 play:0:255 play:0:255 play:0:255 play:0:255 play:0:255 play:0:255 play:0:255
```

## 自动出牌期间增加次数

[Simpleton 增加层数](fixtures/simpleton-growing-autoplay.json)在回合末自动打出另一张 Simpleton，再继续执行新增次数，核对攻击伤害、牌堆和随机流。

```bash
dotnet artifacts/bin/Differential/release/Differential.dll --native-effect-check tests/Differential/fixtures/simpleton-growing-autoplay.json play:0:255 end
```

## 出牌期间恢复升级

[混沌恢复升级](fixtures/chaos-dampen-restored-midplay.json)先由法师骑士降级混沌，再由第一次充能激发暗球击杀施法者。原版当场恢复升级并继续生成第二颗球；核对次数、充能球队列、格挡和随机流。

```bash
dotnet artifacts/bin/Differential/release/Differential.dll --native-effect-check tests/Differential/fixtures/chaos-dampen-restored-midplay.json end play:0:255
```

## 回合准备枚举

```bash
dotnet artifacts/bin/Differential/release/Differential.dll --setup-enumerate <root> [--setup-turn 1|2]
```

在 `SetupPlayerTurn` 入口导入 Start 根，枚举全部准备计划，再按计划逐一重建原生准备页比较 Play 根；输出 `SETUP_ENUM`/`ENUM`/`PLAN`/`SETUP_NATIVE`。冻结 fixture 还会比较 `config.br` 的数据段、Bound 取舍、生产请求子部件、短搜重放与 `golden.br` 根集合。`--setup-turn 2` 先结束第 1 回合，用于后续回合、BeforeHandDraw/AfterPlayerTurnStart 多段和 AutoPrePlay 选择。

## 重新捕获根

```bash
dotnet artifacts/bin/Differential/release/Differential.dll --root qf-nightmare-detached --recapture-root --out .local/recapture
dotnet artifacts/bin/Differential/release/Differential.dll --all --jobs 4 --recapture-root --out .local/recapture-all
```

按与 `--config-compare` 相同的导入、前缀回放、回合准备枚举路径重建根和 `config.br`，写出 `<out>/<root>/roots.gold` 与 `<out>/<root>/config.br`，交给 `Golden rerecord --recapture-root` 使用（见 [测试与验证](../../docs/testing.md#54-重新捕获根)）。

## 实机请求与对照

```bash
dotnet artifacts/bin/Differential/release/Differential.dll --emit-live-requests .local/live-requests --all
dotnet artifacts/bin/Differential/release/Differential.dll --emit-live-requests .local/live-requests --roots-file .local/live-roots.txt
dotnet artifacts/bin/Differential/release/Differential.dll --live-compare .local/live-results
dotnet artifacts/bin/Differential/release/Differential.dll --search-compare .local/live-results
```

- `--emit-live-requests`：为 Mod 无头测试生成请求；需要 `--root`、`--roots-file` 或 `--all`。可加 `--search-tier`、`--search-normal`、`--search-cancel-after-ms N`、`--full-combat`。
- `--live-compare`：比较游戏写出的 `BATL`、`RULE`、`SREQ.capture`、`native.txt`。
- `--search-compare`：重解游戏的 `SREQ` 并比较 `SRES`，同时核对离线组装的请求。

启动脚本是 [`tools/testing/run-headless.sh`](../../tools/testing/run-headless.sh)。

## 离线整场自动战斗

质量目录本身就是集合：`--list-quality-roots` 枚举 `tests/corpora/quality/` 下带 `request.json` 的子目录，共 129 个，不启动战斗。`--offline-combat` 不写 `--root`/`--roots-file` 时使用同一组根；自定义 `--corpora` 目录同样按其中的 `request.json` 枚举。

```bash
dotnet artifacts/bin/Differential/release/Differential.dll --list-quality-roots
dotnet artifacts/bin/Differential/release/Differential.dll --offline-combat --corpora tests/corpora --jobs 4 \
  --out .local/offline-combat/default
dotnet artifacts/bin/Differential/release/Differential.dll --offline-combat --root quality-DEFECT-000 \
  --search-tier Medium --out .local/offline-combat/one
# 计时研究：恢复生产墙钟截止（结果会随机器负载变化）
dotnet artifacts/bin/Differential/release/Differential.dll --offline-combat --root quality-DEFECT-000 \
  --wall-clock --out .local/offline-combat/one-wall
```

不启动 Godot，用与 Mod 相同的 `CombatPilot` 在内核里打完一个根。每根写 `<out>/<root>/full-combat.json`，父进程写 `<out>/summary.json`。`--search-tier` 默认 `Medium`；`--memory-budget-mb` 或 `--memory-budget-bytes` 覆盖搜索内存预算（默认按 16 GiB 机器的 15% 计）。实验结果写进 `--out` 指定的本地目录，不提交。

默认成员预算是可复现的固定节点上限：每个成员最多展开 `宽度 × 512` 个节点，协调器的成员截止和校验截止读一个不前进的时钟，因此搜索不看墙钟，两个并发进程在同一台满载机器上也得到相同的展开数和路线；成员内部固定单线程，`--search-threads` 只能为 1。`--wall-clock` 改用生产预算（每宽度 50 ms 的软时间和墙钟截止，加上 `宽度 × 1024` 的节点上限，先到先停），只用于计时研究，该模式可用 `--search-threads N`（默认 1）。`summary.json` 和每局 `full-combat.json` 的 `searchBudget` 记录本次预算：可复现模式为 `mode=reproducible`、`maxExpandedNodesPerWidth=512`、`searchThreads=1`，墙钟模式为 `mode=wall-clock`、`millisecondsPerWidth=50`、`maxExpandedNodesPerWidth=1024`。

可复现模式的节点预算按 Medium 墙钟基线标定：整场加权展开速度约为 11.3 节点/ms，50 ms/宽度约合 565 节点/宽度；取 512 后，基线上所有在墙钟截止前自然结束的成员都低于该预算。固定预算是可跨机器比较的确定性近似，不声明与任意机器上的生产计时逐局相同。

`--requests-file <file>` 直接运行 sts2-sim 导出的 `OfflineRequest` JSON，不走质量语料的目录/spec 查找。文件每行是 `<request.json>` 或 `<结果目录名>=<request.json>`；相对路径按列表文件所在目录解析。名称必须唯一、是合法目录名，默认取文件名（不含扩展名）。父进程为每个请求启动一个子进程，`--jobs` 控制并发；每行的名称就是 `<out>/<名称>/full-combat.json` 的目录名。单个请求也可以只给 `--root <名称>`，但必须同时给同一份列表。

```bash
dotnet artifacts/bin/Differential/release/Differential.dll --offline-combat \
  --requests-file .local/sts2-sim-sample.txt --jobs 8 --out .local/sts2-sim-eval
```

`tools/testing/sample-sts2-sim.py` 按牌组中的卡牌 id 从 sts2-sim 导出树抽样（默认每张最多 25 局、按 `scenarioId` 去重并尽量覆盖不同幕和遭遇），输出上述列表格式；`tools/testing/compare-offline-results.py` 比较两次离线整场结果目录的胜负和失血，并按角色/牌汇总。两个脚本的完整用法见 [测试与验证](../../docs/testing.md#71-离线整场自动战斗)。

## 补录 D2 成员请求

`--capture-d2 <目录>` 在给定根上建出生产开局，只跑输入稳定边界的一次生产搜索，把 `CombatSearchCoordinator` 实际发出的每个成员 `SearchCase` 按当前 `SREQ` 编码写成 `<目录>/<root>/requests/<sha256>.request.br`，同时写 `<目录>/<root>/capture.json` 和汇总 `<目录>/capture-summary.json`。成员搜索使用 D2 回归预算（去掉墙钟、固定节点/内存上限），所以同一输入重复录入得到同样的请求；协调器的组合、药水阶段、女王与准备补搜成员仍走生产计划。

```bash
# 单个根
dotnet artifacts/bin/Differential/release/Differential.dll --offline-combat \
  --capture-d2 .local/d2-capture --root tw-thieving-hopper --search-tier Medium

# 多个根；每个根一个子进程，输出目录可复用，capture-summary.json 汇总已有根
dotnet artifacts/bin/Differential/release/Differential.dll --offline-combat \
  --capture-d2 .local/d2-capture --roots-file .local/d2-capture-roots.txt --jobs 1
```

不同根需要不同生产设置时分次运行，后一次不会删除前一次的根目录。入口处理普通 Play 根，包括场景明确指定的较后回合；开局就带回合准备选择的根会显式失败。当前补录使用的根和设置：

| 分支 | 根 | 设置来源 |
| --- | --- | --- |
| `TheftPolicy.PreserveResources` | `tw-thieving-hopper`（`THIEVING_HOPPER_WEAK`） | 根上自动判定：`SearchPolicyCapture.ResolveTheftPolicy` 对 ThievingHopper / GremlinMerc 返回 `PreserveResources`；生产控制器 `CombatSessionController.BeginCombat` 对 `IsTheftApplicable` 的根也初始化为 `PreserveResources`。 |
| `PreserveReplayAllocatorOpening` | `tw-throwing-axe` | 根上有未使用的 `THROWING_AXE`；`SearchRequestCompiler.HasUnusedCardReplayAllocator` 为真时写入。 |
| `BrightestFlameMaxHpLossLimit` | `ec-c-ancient` | `--brightest-flame-max-hp-loss-limit 2` 映射生产设置 `SolverSettingsData.Search.BrightestFlameMaxHpLossLimit`（默认 `null`，范围 0..1000）。 |
| `SearchEvaluation.Setup` | `a3-queen-boss`、`tw-queen-setup-stages` | 生产计划对首领/第三幕精英打开 `SetupStrategies`；两个根都是 Queen 首领开局。 |
| `SearchEvaluation.ContinuousSetup` | `tw-queen-setup-stages` | 只在一个用药阶段加入；该根带一瓶药水，并用 1 点生命让第一遍搜索以失败路线结束后进入用药阶段。 |
| `QueenSearchPolicy` | `a3-queen-boss`、`tw-queen-setup-stages` | `QueenSearchPolicy.Capture` 要求第 1 回合、`QUEEN` + `TORCH_HEAD_AMALGAM` 两个敌人；两个根都满足。 |

`tw-throwing-axe` 和 `tw-queen-setup-stages` 是按现有 fixture 写法新增的最小开局；前者只注入未使用的投掷斧，后者只保留 1 点生命、一瓶 `FIRE_POTION` 与一张 `INFLAME`，让协调器完整走到两个用药阶段，搜索本身仍然很小。

把捕获目录并入 D2 时，用 `Golden refreeze` 的 `--add-requests`：

```bash
dotnet run --project tests/Golden -c Release --no-build -- \
  refreeze tests/Golden/data .local/golden-refreeze --jobs 8 \
  --add-requests .local/d2-capture --reason "<补录原因>"
```

`--add-requests` 会按 `capture.json` 累计捕获调用数，把新请求按编码后的 SHA-256 去重写入 `d2/requests`，补上 `rules-index`，再重算全部期望结果并重写 manifest。相同的请求去重；期望结果重新计算，只有结果字节变化时才改写。

## 原版逐动作与终局对照

```bash
# 当前质量语料，CombatPilot 低档；默认并行 8 个子进程
dotnet artifacts/bin/Differential/release/Differential.dll --combat-pilot-compare

# 单根；终局有差异时退出码为 1
dotnet artifacts/bin/Differential/release/Differential.dll --combat-pilot-compare --pilot-root quality-IRONCLAD-001

# 对一个目录里的 OfflineRequest 逐个对照，并写逐用例 TSV
dotnet artifacts/bin/Differential/release/Differential.dll --combat-pilot-compare \
  --pilot-dir .local/sts2-sim-export --pilot-jobs 4 --pilot-shard 0 2 \
  --pilot-results .local/sts2-sim-diff/results.tsv

# 单请求默认使用请求里的 searchTier；根 fixture/pilot-dir 仍默认 Low。可用 --pilot-tier 覆盖
dotnet artifacts/bin/Differential/release/Differential.dll --combat-pilot-compare \
  --pilot-request .local/evidence/requests/FS1-REGENT-A10-D413F4C2-Act2-F049-Boss-QUEEN_BOSS-31.json
dotnet artifacts/bin/Differential/release/Differential.dll --combat-pilot-compare \
  --pilot-request .local/evidence/requests/FS1-REGENT-A10-D413F4C2-Act2-F049-Boss-QUEEN_BOSS-31.json \
  --pilot-tier Medium
```

用原版创建战斗，低档组合搜索后通过原版动作执行，核对每个稳定边界与终局合同。`--pilot-dir` 目录里的每个 `*.json` 是一份请求，仍然一请求一子进程；`--pilot-shard i n` 和 `--pilot-results` 与按根名运行时含义相同。子进程入口是 `--pilot-request <文件>`。它和 `--offline-combat` 的内核回放评测是两回事。

设置 `STS2_SOLVER_PILOT_EVIDENCE=<目录>` 时，逐动作对照把偏差的预测 BATL、实际 BATL、规则和字段差异保存到用例子目录，便于独立复查。

## 输入

- fixture：`tests/corpora/fixtures/<root>.json`；
- 质量语料：`tests/corpora/quality/<name>/spec.json` 与 `request.json`，根名为 `quality-<name>`。

请求 DTO 只覆盖冻结输入、生成场景规格与评估政策实际用到的字段，其中包括会影响政策的覆盖项（`growthBudgets`、`ignoreGrowthRewards`、两个 Boss 策略、`theftPolicyForTest`、`potionDefaultModeForTest`、`potionDirectivesForTest`、`act3BossStrategyForTest`）。未知字段和不支持的搜索或部署取值都显式失败。

## 回血估算与提前停止

原版根测试覆盖有限回血估算、忽略外部回调的策略及完整胜利路线的逐动作核对：

```bash
dotnet artifacts/bin/Differential/release/Differential.dll --healing-bound-check tests/Differential/fixtures/fool-wounded-healing-stop.json 0
dotnet artifacts/bin/Differential/release/Differential.dll --healing-bound-check tests/Differential/fixtures/fool-component-healing.json 0
dotnet artifacts/bin/Differential/release/Differential.dll --healing-bound-check tests/corpora/fixtures/vg1-regeneration.json 21
dotnet artifacts/bin/Differential/release/Differential.dll --healing-bound-check tests/Differential/fixtures/healing-estimate-burst.json 20
dotnet artifacts/bin/Differential/release/Differential.dll --healing-bound-check tests/Differential/fixtures/healing-estimate-stolen.json estimate:0
dotnet artifacts/bin/Differential/release/Differential.dll --healing-bound-check tests/Differential/fixtures/healing-estimate-dragon-fruit.json estimate:0/2
```

场景含动作前缀时，先逐动作核对原生执行，再从执行后的游戏状态导入根。第二个参数是含战后回血的剩余回血估算，可用 `回血量/最大生命增量` 同时检查最大生命收益；`estimate:数值` 只核对估算，适用于其它资源目标阻止按血量停搜的场景；传入 `unknown` 检查因成长等政策或未覆盖来源而不设置目标的情况。末尾可传入 `Loadout.dll` 路径，测试外部回调及其召唤能力配置不会改变原版回血估算。测试只在独立宿主内注册回调与修改临时状态。


## 原生随机动作对照

`--native-effect-check <request.json> random:<seed>:<steps>` 从原生场景开始，
按固定种子选择合法出牌、用药、结束回合及牌内选择，逐动作检查完整稳定状态和随机流。
终局另与原版清理前捕获的终局合同核对；到达步数上限只表示该前缀通过，不表示整场已结束。
输出包含每一步动作、实际打出的卡牌计数、执行步数和结局，可按相同输入和种子重放。
这项检查补充求解路线之外的动作顺序，不能替代搜索质量评估。

旋律回归核对指挥棒在制胜出牌后的触发，以及敌方回合战败时本轮的触发记录。

```bash
dotnet artifacts/bin/Differential/release/Differential.dll --native-effect-check tests/Differential/fixtures/fool-melody-lethal.json play:0:2
dotnet artifacts/bin/Differential/release/Differential.dll --native-effect-check tests/Differential/fixtures/fool-baton-enemy-turn.json play:0:2 end
```


炫技成长用例同时持有牌组原卡和临时牌。打出两张后重新导入，击杀应兑现一次成长，直接结束回合应兑现零次。

```bash
dotnet artifacts/bin/Differential/release/Differential.dll --native-effect-check tests/Differential/fixtures/fool-show-off-growth.json growth-target:ShowOff:1 play:0:255 play:0:255 recapture growth-target:ShowOff:1 growth-reward:ShowOff:0 play:0:2 growth-reward:ShowOff:1
dotnet artifacts/bin/Differential/release/Differential.dll --native-effect-check tests/Differential/fixtures/fool-show-off-growth.json play:0:255 play:0:255 end growth-target:ShowOff:1 growth-reward:ShowOff:0
```

### 新模式组合回归

下列场景保留原生开局与领域效果，固定随机动作种子，覆盖附魔重复出牌、同名牌选择、
笔尖预览、充能时能力行移动、镀层与灾厄、自动打牌后的束缚、临时牌槽身份和抽牌致胜。
每一步均比较原生边界；临时牌槽仅统一编号，同时保留牌值与能力引用关系。

```bash
dotnet artifacts/bin/Differential/release/Differential.dll --native-effect-check tests/Differential/fixtures/mode-replay-enchantment.json random:21104:60
dotnet artifacts/bin/Differential/release/Differential.dll --native-effect-check tests/Differential/fixtures/mode-pile-choice-identity.json random:21113:60
dotnet artifacts/bin/Differential/release/Differential.dll --native-effect-check tests/Differential/fixtures/mode-pen-nib-preview.json random:21177:60
dotnet artifacts/bin/Differential/release/Differential.dll --native-effect-check tests/Differential/fixtures/mode-lightning-rod.json random:21515:60
dotnet artifacts/bin/Differential/release/Differential.dll --native-effect-check tests/Differential/fixtures/dread-plating-doom.json random:21684:60
dotnet artifacts/bin/Differential/release/Differential.dll --native-effect-check tests/Differential/fixtures/mode-hellraiser-bound.json random:21176:60
dotnet artifacts/bin/Differential/release/Differential.dll --native-effect-check tests/Differential/fixtures/mode-detached-card-order.json random:21854:60
dotnet artifacts/bin/Differential/release/Differential.dll --native-effect-check tests/Differential/fixtures/mode-detached-card-hole.json random:21206:60
dotnet artifacts/bin/Differential/release/Differential.dll --native-effect-check tests/Differential/fixtures/mode-draw-lethal.json random:21244:60
```

独白的监听器顺序、多个实例，以及领域限制下的自动出牌与致胜边界：

```bash
dotnet artifacts/bin/Differential/release/Differential.dll --native-effect-check tests/Differential/fixtures/mode-monologue-order.json play:0:255 play:0:255 play:0:255 play:0:255 play:0:255
dotnet artifacts/bin/Differential/release/Differential.dll --native-effect-check tests/Differential/fixtures/mode-monologue-instances.json play:0:2
dotnet artifacts/bin/Differential/release/Differential.dll --native-effect-check tests/Differential/fixtures/mode-crimson-mantle-row.json random:41175:60
dotnet artifacts/bin/Differential/release/Differential.dll --native-effect-check tests/Differential/fixtures/mode-spinner-lethal.json random:41730:60
dotnet artifacts/bin/Differential/release/Differential.dll --native-effect-check tests/Differential/fixtures/dread-eidolon-sloth.json random:41835:60
```

设置 `STS2_SOLVER_NATIVE_EVIDENCE=<目录>` 后，偏差会保存动作前状态、预测状态、
实际状态文本及 BATL/RULE，用于复现和定位。


## 事件遗物与开局准备

规则表检查同时验证原版非废弃遗物和单人卡牌的定义覆盖。宠物、重复升级及新版偷牌限制的定向原版对照：

```bash
dotnet artifacts/bin/Differential/release/Differential.dll --native-effect-check tests/corpora/fixtures/relic-wuppy-overkill-necrobinder.json end end end
dotnet artifacts/bin/Differential/release/Differential.dll --native-effect-check tests/corpora/fixtures/event-dagger-repeat-upgrade.json play:1:255 play:1:255 play:0:2
dotnet artifacts/bin/Differential/release/Differential.dll --native-effect-check tests/corpora/fixtures/v113-helix-drill-free-transfigure.json play:0:255:1 play:0:2
dotnet artifacts/bin/Differential/release/Differential.dll --native-effect-check tests/corpora/fixtures/v113-hopper-quest.json end end
dotnet artifacts/bin/Differential/release/Differential.dll --setup-enumerate opening-big-hat
dotnet artifacts/bin/Differential/release/Differential.dll --setup-enumerate opening-power-cell
dotnet artifacts/bin/Differential/release/Differential.dll --setup-enumerate opening-whispering-earring-choices
```

开局对照覆盖遗物造牌、抽牌优先级、赌博筹码候选变化和低语耳环的自动选择；每条准备计划均与原版比较完整状态。


## 药水槽容量

以下场景实际执行扩槽遗物的获得效果：恐惧模式故障机器人获得 Alchemical Coffer 后为 7 槽，叠加 Phial Holster 和 Potion Belt 后为 10 槽。极速场景在 Potion Belt 和 Alchemical Coffer 的 9 槽基础上，将槽数设为三次商店扩槽后的 12，逐步对照第 6～12 槽用药。

```bash
dotnet artifacts/bin/Differential/release/Differential.dll --native-effect-check tests/Differential/fixtures/potion-capacity-coffer.json potion:5:255 potion:6:255
dotnet artifacts/bin/Differential/release/Differential.dll --native-effect-check tests/Differential/fixtures/potion-capacity-stacked.json potion:5:255 potion:6:255 potion:7:255 potion:8:255 potion:9:255
dotnet artifacts/bin/Differential/release/Differential.dll --native-effect-check tests/Differential/fixtures/potion-capacity-blitz.json potion:5:255 potion:6:255 potion:7:255 potion:8:255 potion:9:255 potion:10:255 potion:11:255
```

--import-negative 同时检查 7、10、12 槽和最高槽位的药水均能导入，13 槽明确拒绝。KernelChecks 覆盖高槽位搜索、免费生成药水标记、打包复制与编码往返。

## 奥斯提献祭与重新召唤

先让奥斯提攻击，再献祭并于同一回合重新召唤，最后打出 `Rattle`。核对在场状态、保留对象与本回合攻击历史；第二个用例移除初始能力，验证奥斯提不再被能力保留在宠物列表时的原生行为。

```bash
dotnet artifacts/bin/Differential/release/Differential.dll --native-effect-check tests/Differential/fixtures/osty-sacrifice-revive.json play:0:2 play:0:255 play:0:255 play:0:2 end
dotnet artifacts/bin/Differential/release/Differential.dll --native-effect-check tests/Differential/fixtures/osty-unretained-revive.json play:0:2 play:0:255 play:0:255 play:0:2 end
```


### 遗物导入与小数格挡检查

逐一检查当前游戏全部已注册遗物的初始、熔化及投影字段非零状态，核对共享清单、原生投影和快照往返：

    dotnet run --project tests/Differential -c Release -- --relic-import-audit tests/Differential/fixtures/relic-room-conch-elite.json

坚韧之环在脆弱和敏捷下保存 4.5 点格挡，连续打出两张后逐回合与原引擎核对：

    dotnet run --project tests/Differential -c Release -- --native-effect-check tests/Differential/fixtures/toric-fractional-block.json play:0:255 play:0:255 end end end


小于 1 点的格挡仍应触发势不可当；药水重新入包应撤销腰带扣的敏捷；幻象复活后应正确恢复临时降低的力量：

    dotnet run --project tests/Differential -c Release -- --native-effect-check tests/Differential/fixtures/toric-subunit-block.json play:0:255 play:0:255 end end end
    dotnet run --project tests/Differential -c Release -- --native-effect-check tests/Differential/fixtures/belt-buckle-alchemize.json potion:0:255 play:0:255 play:0:255 end
    dotnet run --project tests/Differential -c Release -- --native-effect-check tests/Differential/fixtures/shackling-illusion-revive.json end potion:0:255 play:0:3 end end


情感芯片按原生伤害历史判断，缓冲抵消的伤害和致命伤害都应保留记录：

    dotnet run --project tests/Differential -c Release -- --native-effect-check tests/Differential/fixtures/emotion-chip-buffer.json end end end
    dotnet run --project tests/Differential -c Release -- --native-effect-check tests/Differential/fixtures/emotion-chip-lethal.json end end


消耗牌的复制品保留复制时的免费效果；玩家因灾厄死亡后不再结算招架盾，随机数也不再推进：

    dotnet run --project tests/Differential -c Release -- --native-effect-check tests/Differential/fixtures/burning-sticks-free-skill.json random:7:12
    dotnet run --project tests/Differential -c Release -- --native-effect-check tests/Differential/fixtures/parrying-shield-doom-loss.json end

### 回合边界与组合效果

情感芯片的历史按玩家回合编号滚动，覆盖敌方回合结束战斗、灾厄结束战斗，以及荆棘击杀最后敌人后精灵药水复活的情况：

    dotnet run --project tests/Differential -c Release -- --native-effect-check tests/Differential/fixtures/emotion-chip-enemy-side-terminal.json play:0:255 end
    dotnet run --project tests/Differential -c Release -- --native-effect-check tests/Differential/fixtures/emotion-chip-doom-terminal.json play:0:255 end potion:0:2 end
    dotnet run --project tests/Differential -c Release -- --native-effect-check tests/Differential/fixtures/emotion-chip-thorns-fairy.json end end

已有灾厄收到零层数施加时仍记录施加事件；人工制品抵消该事件时同样记录，没有灾厄的目标则不新增零层能力：

    dotnet run --project tests/Differential -c Release -- --native-effect-check tests/Differential/fixtures/blight-zero-existing-doom.json play:0:2 play:0:255
    dotnet run --project tests/Differential -c Release -- --native-effect-check tests/Differential/fixtures/blight-zero-doom-artifact.json play:0:2 play:0:255
    dotnet run --project tests/Differential -c Release -- --native-effect-check tests/Differential/fixtures/blight-zero-new-doom.json play:0:2 play:0:255

敌方回合内自动出牌产生的临时费用在该回合末清除；独白与仪式按能力顺序结算，核对力量能力的移除和重新加入：

    dotnet run --project tests/Differential -c Release -- --native-effect-check tests/Differential/fixtures/enemy-turn-autoplay-cost-cleanup.json end
    dotnet run --project tests/Differential -c Release -- --native-effect-check tests/Differential/fixtures/monologue-ritual-order.json play:0:255 play:0:255 potion:0:255 end

补货在自身死亡监听器中生成替代敌人，后续爆炸触发的地狱火应命中新生成的敌人：

    dotnet run --project tests/Differential -c Release -- --native-effect-check tests/Differential/fixtures/stock-explosive-inferno.json play:0:2

反向获得仪式，以及同时存在两个独白实例时，分别核对能力顺序和各实例的临时力量：

    dotnet run --project tests/Differential -c Release -- --native-effect-check tests/Differential/fixtures/monologue-ritual-order.json potion:0:255 play:0:255 play:0:255 end
    dotnet run --project tests/Differential -c Release -- --native-effect-check tests/Differential/fixtures/monologue-instances-ritual.json play:0:255 play:0:255 play:0:255 potion:0:255 end

重复出牌效果依次消耗后，后续能力仍应被正确找到；木乃伊之手的耗资源候选不包括 X 费牌；君主之剑被降级时保留锻造伤害：

    dotnet run --project tests/Differential -c Release -- --native-effect-check tests/Differential/fixtures/burst-duplication-consume.json potion:0:255 play:0:255
    dotnet run --project tests/Differential -c Release -- --native-effect-check tests/Differential/fixtures/mummified-hand-x-cost.json play:0:255
    dotnet run --project tests/Differential -c Release -- --native-effect-check tests/Differential/fixtures/sovereign-blade-dampen.json play:0:255 end

药水生成的 ShowOff 同样需要按实例结算；两个实例在回合末都应移除：

    dotnet run --project tests/Differential -c Release -- --native-effect-check tests/Differential/fixtures/generated-show-off.json random:300793:100

CrushUnder 和 DyingStar 在伤害前记录减力量的目标，死亡后新生成的敌人不受该次减力量影响：

    dotnet run --project tests/Differential -c Release -- --native-effect-check tests/Differential/fixtures/crush-under-death-spawn.json play:0:255
    dotnet run --project tests/Differential -c Release -- --native-effect-check tests/Differential/fixtures/dying-star-death-spawn.json play:0:255

随机原版游走遇到状态容量边界时输出 `NATIVE_WALK_LIMIT`，随后报告已经核对的动作数；该记录只表示通过的前缀，不能计作完整战斗通过。

药水耗尽手牌后触发无尽陀螺；额外回合清空当前回合失血记录；奥斯提反击结束战斗时保留此前的伤害历史：

    dotnet run --project tests/Differential -c Release -- --native-effect-check tests/Differential/fixtures/ashwater-unceasing-top.json potion:0:255:1
    dotnet run --project tests/Differential -c Release -- --native-effect-check tests/Differential/fixtures/extra-turn-hp-history.json play:0:2 recapture end
    dotnet run --project tests/Differential -c Release -- --native-effect-check tests/Differential/fixtures/emotion-chip-hp-trigger-terminal.json play:0:255 end

批量死亡中的嵌套自动出牌不应提前移除其他死亡目标的能力；ToughEgg 孵化保留 Impaled：

    dotnet run --project tests/Differential -c Release -- --native-effect-check tests/Differential/fixtures/explosive-batch-autoplay.json play:0:255
    dotnet run --project tests/Differential -c Release -- --native-effect-check tests/Differential/fixtures/impaled-hatch.json random:600784:100

熵按原卡的角色卡池变牌；自动出牌杀死 Dampen 施加者后，Catastrophe 使用恢复升级后的次数；复制牌不继承原牌的出牌历史；KnifeTrap 在飞刀被阻止时继续处理其余飞刀：

    dotnet run --project tests/Differential -c Release -- --native-effect-check tests/Differential/fixtures/entropy-other-character.json random:800297:100
    dotnet run --project tests/Differential -c Release -- --native-effect-check tests/Differential/fixtures/catastrophe-dampen-autoplay.json random:800997:100
    dotnet run --project tests/Differential -c Release -- --native-effect-check tests/Differential/fixtures/clone-return-history.json random:900104:100
    dotnet run --project tests/Differential -c Release -- --native-effect-check tests/Differential/fixtures/perfect-fit-copy-shuffle.json end
    dotnet run --project tests/Differential -c Release -- --native-effect-check tests/Differential/fixtures/debt-turn-end.json end
    dotnet run --project tests/Differential -c Release -- --native-effect-check tests/Differential/fixtures/entropy-after-lethal-turn-start.json end
    dotnet run --project tests/Differential -c Release -- --native-effect-check tests/Differential/fixtures/rolling-boulder-explosive-defeat.json end
    dotnet run --project tests/Differential -c Release -- --native-effect-check tests/Differential/fixtures/mini-regent-child-of-the-stars.json play:0:255
    dotnet run --project tests/Differential -c Release -- --native-effect-check tests/Differential/fixtures/rain-shot-vigor.json play:0:2
    dotnet run --project tests/Differential -c Release -- --native-effect-check tests/Differential/fixtures/distilled-chaos-make-it-so.json play:0:255 play:0:255 potion:0:255
    dotnet run --project tests/Differential -c Release -- --native-effect-check tests/Differential/fixtures/distilled-chaos-nested-havoc.json play:0:255 play:0:255 potion:0:255
    dotnet run --project tests/Differential -c Release -- --native-effect-check tests/Differential/fixtures/knife-trap-blocked-autoplay.json random:900245:100

「幻景」自动打出另一张「幻景」时，外层应继续打出已经移入弃牌堆的两张防御。不可打出的牌留在消耗堆，已经生效并离开战斗的能力牌只结算一次。

    dotnet run --project tests/Differential -c Release -- --native-effect-check tests/Differential/fixtures/eidolon-nested.json play:0:255 recapture

连续弃牌期间，Tingsha 击杀施加 Dampen 的骑士，剩余手牌恢复升级后仍应按原顺序弃掉。

    dotnet run --project tests/Differential -c Release -- --native-effect-check tests/Differential/fixtures/discard-dampen.json end play:0:255 recapture

临时属性的 BeforeApplied 引发死亡后，不再给已死亡的幻象补入临时能力：

    dotnet run --project tests/Differential -c Release -- --native-effect-check tests/Differential/fixtures/temporary-stat-death-before-apply.json random:1000555:100

Omnislice 重复打出时，已死亡的原目标不产生新伤害，也不重复复制上次伤害：

    dotnet run --project tests/Differential -c Release -- --native-effect-check tests/Differential/fixtures/omnislice-repeat-dead-target.json potion:0:255 play:0:2

回合开始的加格挡触发势不可挡并结束战斗后，不再进入能量重置回调；ArtOfWar 保留上一回合记录：

    dotnet run --project tests/Differential -c Release -- --native-effect-check tests/Differential/fixtures/energy-reset-after-terminal-block.json random:1200012:100

出牌回调生成手牌后，同名卡监听仍按原实例各结算一次；WitheringPresence 不能让两张 Pinpoint 的减费串到同一张上：

    dotnet run --project tests/Differential -c Release -- --native-effect-check tests/Differential/fixtures/card-listener-generated-hand.json random:1300285:100


### v0.114.0 战斗差分

以下场景逐动作对照原引擎，覆盖卷轴反伤致死后的纸割、双牌变换的手牌顺序、枯萎的实例伤害，以及计算型卡牌重新导入后的伤害和格挡。

    dotnet run --project tests/Differential -c Release -- --native-effect-check tests/Differential/fixtures/v114-wither-recapture.json recapture end
    dotnet run --project tests/Differential -c Release -- --native-effect-check tests/Differential/fixtures/v114-calculated-cards.json recapture play:0:255 play:0:2
    dotnet run --project tests/Differential -c Release -- --native-effect-check tests/Differential/fixtures/v114-scroll-retaliation.json end recapture
    dotnet run --project tests/Differential -c Release -- --native-effect-check tests/Differential/fixtures/v114-punch-transform-order.json play:0:2 recapture
    dotnet run --project tests/Differential -c Release -- --native-effect-check tests/Differential/fixtures/v114-expose-block-break.json play:0:2 recapture

检查随机能力牌、其施加的能力以及后续生成的牌和卡池，同时覆盖战斗开始和前缀重放两种规则导入路径：

    dotnet run --project tests/Differential -c Release -- --native-effect-check tests/Differential/fixtures/abundance-generation-closure.json generation-closure play:0:255:2 play:0:255 end

女王的束缚计数只记录本回合成功施加的次数。抽到已经被束缚的牌后，再抽一张普通牌核对剩余次数：

    dotnet run --project tests/Differential -c Release -- --native-effect-check tests/Differential/fixtures/redraw-bound-card.json play:0:255 play:0:255

荆棘在佣兵攻击期间将其击杀后，重新导入战斗并核对尚未追回的金币：

    dotnet run --project tests/Differential -c Release -- --native-effect-check tests/Differential/fixtures/thorns-gremlin-merc-theft.json potion:0:255 end recapture outstanding-gold:0

攻击命中触发灾厄或中毒时，额外伤害在滑溜消耗层数前结算：

    dotnet run --project tests/Differential -c Release -- --native-effect-check tests/Differential/fixtures/on-hit-debuff-slippery.json play:0:2

### 多选顺序、融化纸鹤和嵌套升级

在上述原生效果检查命令中，按以下场景和动作对照原版。逗号分隔的下标表示玩家的点击顺序，从 0 起算。

| 场景 | 动作 |
| --- | --- |
| `melted-paper-krane.json` | `end end end` |
| `hidden-daggers-nested-dampen.json` | `end play:0:255:3` |
| `ordered-sly-discard.json` | `play:0:255:1,0` |
| `ordered-draw-to-hand.json` | `end:1,0` |
| `ordered-stratagem.json` | `play:0:255:1,0` |

### v0.115.0 回合触发差分

```bash
dotnet artifacts/bin/Differential/release/Differential.dll --native-effect-check tests/Differential/fixtures/fool-cadence-reacquire.json play:0:2 play:0:255 recapture play:0:2 play:0:255
dotnet artifacts/bin/Differential/release/Differential.dll --native-effect-check tests/Differential/fixtures/fool-cadence-untagged.json play:0:255 recapture
dotnet artifacts/bin/Differential/release/Differential.dll --native-effect-check tests/Differential/fixtures/regent-bombardment-upgrade.json random:1094315423:150
```

回合开始时，让「混乱」自动打出并重放高射炮，同时消耗已排队的状态牌。

```bash
dotnet artifacts/bin/Differential/release/Differential.dll --native-effect-check tests/Differential/fixtures/mayhem-flak-cannon-replay.json end recapture
```

多张 Imbued 附魔牌开局自动打出时，核对相邻附魔牌的顺序和生成伤口后的弃牌堆。

```bash
dotnet artifacts/bin/Differential/release/Differential.dll --setup-enumerate opening-imbued-generation
```

铁甲战士连续打出「说笑」，每次重新读取战斗状态，再核对 `ANGUISH` 根据本场生成的「悲伤」总数造成的伤害。

```bash
dotnet artifacts/bin/Differential/release/Differential.dll --native-effect-check tests/Differential/fixtures/ironclad-jest.json play:0:255 recapture play:0:255 recapture play:0:2
```

升级后的 `SCULPTING_STRIKE` 在同一页从三张牌中选两张。掩码 5 选第一和第三张。

```bash
dotnet artifacts/bin/Differential/release/Differential.dll --native-effect-check tests/Differential/fixtures/sculpting-strike-multi.json play:0:2:5 recapture end
```

### 历史课复制已变形的攻击牌

打出升级攻击，取回手牌后用 `PRIMAL_FORCE` 变形。验证当步状态、重新导入、固定前缀后的规则表和下回合复制效果。愚者用例覆盖「悲痛一击」打出后直接变为「悲伤」。

```bash
dotnet artifacts/bin/Differential/release/Differential.dll --native-effect-check tests/Differential/fixtures/history-course-transform.json play:0:2 play:0:255:1 play:0:255 recapture generation-closure end
dotnet artifacts/bin/Differential/release/Differential.dll --native-effect-check tests/Differential/fixtures/history-course-mourning.json play:0:2 recapture generation-closure end
```

### 抉择重放受束缚的消耗牌

选择受束缚的震荡波。第一次打出后，后续尝试仍将它送入消耗堆并触发消耗效果。连同抉择自身，本回合共计四次消耗。

```bash
dotnet artifacts/bin/Differential/release/Differential.dll --native-effect-check tests/Differential/fixtures/decisions-bound.json play:0:255:1
```
