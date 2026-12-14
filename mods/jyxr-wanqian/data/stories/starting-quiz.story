# 开局答题
toast(false)
music('音乐.七秀')
background('地图.桃花岛')
change_silver(6666)
change_item('血炼石')
change_item('千珍汤')
change_item('队员召回令')
change_item('虚空结晶')
change_item('战斗加速器')
：[#style=bold][color=cyan]欢迎来到万千群侠世界，请允许我问几个问题[/color]
- [color=magenta]点击进入万千群侠世界..[/color]
：[#style=bold]你在万千群侠世界中想成为以下哪种？
- 一双铁拳无敌天下
  learn_external('主角', '基础拳术', 1)
  change_stat('主角', '拳掌', 30)
  set_model('主角', 'maxrs1lp')
- [color=green]三尺长剑纵横八方[/color]
  learn_external('主角', '基础剑术', 1)
  change_stat('主角', '剑法', 30)
  set_model('主角', 'maxrs2ssbs')
- [color=red]九环神刀败尽英雄[/color]
  learn_external('主角', '基础刀术', 1)
  change_stat('主角', '刀法', 30)
  set_model('主角', 'daokeh')
- [color=yellow]百变奇门胜者为王[/color]
  learn_external('主角', '基础枪术', 1)
  change_stat('主角', '奇门', 30)
  set_model('主角', 'gunnan')
  change_silver(-6666)
- [color=blue]疾光迅雷所向披靡[/color]
  change_item('忘我之书')
- [color=cyan]万法皆通唯我独尊[/color]
  change_stat('主角', '臂力', 6)
  change_stat('主角', '身法', 6)
  change_stat('主角', '悟性', 6)
  change_stat('主角', '福缘', 6)
  change_stat('主角', '根骨', 6)
  change_stat('主角', '定力', 6)
  set_model('主角', 'maxrs1dp')
：[#style=bold]你认为练就一身武功最需要什么？
- [color=red]强大的力量[/color]
  change_stat('主角', '臂力', 10)
- [color=cyan]敏捷的身手[/color]
  change_stat('主角', '身法', 10)
- [color=green]聪慧的头脑[/color]
  change_stat('主角', '悟性', 10)
- [color=blue]坚强的意志[/color]
  change_stat('主角', '定力', 10)
- 妖孽的资质
  change_stat('主角', '根骨', 10)
- [color=yellow]无敌的人品[/color]
  change_stat('主角', '福缘', 10)
：[#style=bold]你最不能忍受的是
- [color=cyan]调戏妇女[/color]
  change_stat('主角', '定力', 20)
- [color=red]爱秀恩爱[/color]
  change_stat('主角', '根骨', 20)
- [color=magenta]美女不泡(帅哥不追)[/color]
  change_stat('主角', '福缘', 20)
- [color=green]欺骗感情[/color]
  change_stat('主角', '悟性', 20)
- [color=yellow]借钱不还[/color]
  change_stat('主角', '臂力', 20)
：[#style=bold]在群侠中你最喜欢的五行是
- 五行之金
  change_item('金源珠')
- [color=green]五行之木[/color]
  change_item('木玄珠')
- 五行之水
  change_item('水魂珠')
- [color=red]五行之火[/color]
  change_item('火神珠')
- [color=yellow]五行之土[/color]
  change_item('土圣珠')
：[#style=bold]你想成为一个怎么样的侠客？
- 锄强扶弱
  change_item('怒不可挡心得')
- [color=green]英俊潇洒[/color]
  change_item('生死轮回')
- [color=cyan]高大威猛[/color]
  change_item('战神之书')
- [color=magenta]风流倜傥[/color]
  change_item('锋芒之术')
- [color=red]下流无耻[/color]
  change_item('生意经')
- [color=blue]阴险狡诈[/color]
  change_item('厚黑学')
- [color=yellow]卑鄙龌龊[/color]
  change_item('迷之空虚')
：[#style=bold]你觉得你最需要什么
- 无坚不摧的神兵
  change_item('虚空结晶')
- [color=green]增强功力的丹药[/color]
  change_item('千珍汤', 3)
- [color=cyan]练就神功的秘籍[/color]
  change_item('格斗之神教学')
- [color=yellow]无穷无尽的财富[/color]
  change_silver(159998)
：[#style=bold]以下你认为的最强的武器是
- 铁拳无双
  change_item('拳倾天下')
- [color=yellow]百变奇门[/color]
  change_item('百变奇门')
- [color=red]九转环刀[/color]
  change_item('一刀两段')
- [color=green]三尺长剑[/color]
  change_item('剑气纵横')
：[#style=bold]选择你的游戏难度
- 简单（新手推荐，仅一周目可选） if round == 1
  set_difficulty('normal')
- [color=yellow]进阶（难度较高）[/color] if round <= 2
  set_difficulty('hard')
- [color=red]炼狱（极度变态狂选这个..请慎重）[/color]
  set_difficulty('crazy')
- [color=red]炼狱[/color] + [color=magenta]无悔（变态+实时存档）[/color]
  set_difficulty('crazy')
  set_no_regret(true)
call 周目奖励
call 试炼之地奖励
：[#style=bold]请输入你的名字
- 继续..
  input_name('主角', '烟雨随风')
：[#style=bold]请选择人物头像
- 继续..
  select_portrait('主角')
：[#style=bold]欢迎来到金庸群侠传的世界
- 继续..
  roll_stats()
toast(true)
jump 新手出生

# 试炼之地奖励
if round == 1
  return
change_item('虚空结晶')
change_item('血炼石')
change_item('千珍汤')
if last_trial_count > 35
  add_random_item(['三分归元气(一次性）', '冰心诀(一次性）', '断脉剑气(一次性）', '鬼谷练气术(一次性）', '天魔无相(一次性）', '如来心经(一次性）', '书生夺命剑(一次性)'], 1)
elif last_trial_count > 25
  add_random_item(['秀水剑法(一次性)', '灵峰剑式(一次性)', '醉八仙(一次性)', '居合贯诚(一次性)', '九转归一(一次性)', '傲寒六诀(一次性)', '圣灵剑法(一次性)', '蚀日剑法(一次性)', '天魔刀法(一次性)', '霹雳雷火刀(一次性)'], 1)
elif last_trial_count > 20
  add_random_item(['唐门刀法(一次性)', '三才化生(一次性)', '吕祖阴阳扇(一次性)', '玄一无相(一次性)', '意剑(一次性)', '君子风剑谱', '残照剑剑谱', '炼气术(一次性）', '吐纳术(一次性）', '少林心法(一次性）'], 1)
elif last_trial_count > 15
  change_item('虚空结晶')

# 周目奖励
if round == 2
  join_random(['虚竹', '冲虚道长', '方证大师', '灭绝师太', '张翠山', '宋远桥', '谢逊', '林朝英', '王重阳', '哑仆', '任我行', '龙岛主', '路飞', '贞子', '灰太狼', '欧阳锋', '段延庆'])
elif round == 3
  join_random(['紫衫龙王', '殷天正', '王重阳', '杨逍', '范遥', '林朝英', '孙不二', '慕容博', '卓一航', '路飞'])
elif round == 4
  join_random(['贞子', '灰太狼', '林月如', '玉真子', '卓一航', '丘处机', '李逍遥'])
elif round >= 5
  join_random(['孙悟空', '绯村剑心', '夏南', '星矢', '哪吒', '龙太子', '赵灵儿', '亚丝娜', '李逍遥', '林月如', '武天君'])
