"""Rebuild PinDo's tiny offline category predictor with Python 3.10+ (stdlib only)."""
import argparse
import base64
import hashlib
import json
import math
import os
import random
import re
import struct
import subprocess
import tempfile
import textwrap
from collections import Counter
from pathlib import Path
from urllib.parse import urlsplit

HERE = Path(__file__).resolve().parent
TARGET = HERE.parent / '源码' / 'TaskCategoryModel.cs'
LABELS = ('work', 'personal', 'research')
DISPLAY = {'work': '工作', 'personal': '个人', 'research': '科研', '-': '不推荐'}
SEED = 50501
SCALE = 4096
# Uncalibrated softmax cutoff. Require a phrase match in addition to the score.
CUTOFF = 0.66
PUBLIC_WEIGHT = 9  # One excerpt + one rewrite per notice, together as heavy as 18 frames.

# Fictional action fragments. Give every class the same wrappers and class count
# to reduce spurious time, punctuation, name and urgency correlations.
ACTIONS = {
    'work': """
核对客户资料 跟进客户需求 更新客户报价 确认报价单 拜访客户 回复客户邮件
提交项目申报书 填写项目申报材料 盖章提交申报书 报送项目预算 项目验收 项目立项
向领导汇报 汇总周报 提交本周周报 写工作总结 发月报 整理工作计划
预约会议室 发会议通知 整理会议纪要 通知部门例会 确认例会时间 跟进周会分工
更新项目排期 跟进排期变动 评审产品需求 对齐需求文档 安排产品上线 上线前回归测试
审核合同 续签采购合同 核对供应商账单 联系供应商 法务审核 找法务盖章
找人事办入职 创建新同事账号 开通办公权限 为同事开权限 核查考勤 通知同事开会
联系财务 报销差旅费 核对报销单 提交出差申请 订出差酒店 提醒财务付款
调整部门预算 上报预算 走采购审批 跟进审批进度 开发票 对公转账
准备投标文件 复核招标材料 对接招标公司 整理销售数据 汇总销售额 核对业绩
面试候选人 筛选候选人简历 安排面试 调整招聘计划 更新员工手册 约经理签字
处理客服工单 回复客服消息 核实订单退款 盘点库存 更新店铺信息 核对退款订单
筹备新品发布会 协调发布会场地 准备接待来访 接待合作方 打印办公资料 整理公司印章
给运营发报表 核对运营数据 推送活动方案 制作汇报材料 给总监过方案 提交年终总结
检查服务器 发布软件版本 修正程序缺陷 更新产品文档 提交代码审查 检查网站部署
安排培训课程 修改教案 给学生发通知 提交课表 核对工资表 交接工作
""",
    'personal': """
陪妈妈看病 带爸妈去医院 给爸妈打电话 陪爸爸散步 回家看父母 和家人视频
接孩子放学 送孩子上学 检查孩子作业 参加家长会 送娃去幼儿园 去接娃
去超市买菜 去菜场买鸡蛋 买点水果 补充牛奶 买面包 买生姜和大蒜
准备晚饭 做晚餐 学炒菜 去餐厅吃饭 买早餐 采购家里用品
给朋友过生日 挑生日礼物 买节日礼物 给妹妹买书 约朋友吃饭 和室友聚餐
预约牙医 去看牙医 去医院复诊 陪家人复诊 预约体检 激活医保卡
按时吃药 预约挂号 买常用药 去医院取药 检查视力 做核酸
拿快递 取快递包裹 查收快递柜取件码 去驿站取件 把包裹带回家 去寄快递
付房租 续交房租 联系房东 找房东修水管 联系物业 交水费电费
交电费 去物业取钥匙 配家门钥匙 打扫房间 晒被子 收拾厚被子
洗衣服 换床单 扔垃圾 给垃圾分类 下楼遛狗 买猫粮
晨跑 晚上跑步 买跑步鞋 去健身房 去游泳 骑自行车
周末爬山 和朋友去爬山 规划登山路线 整理登山装备 买双运动鞋 去打羽毛球
买飞机票 收拾行李 续办护照 收好护照 放好钱包 检查随身行李
买火车票 安排假期旅行 预订民宿 给汽车做保养 去加油 去洗车
还信用卡 充值话费 修家里的灯 浇花 把书还给图书馆 看电影
""",
    'research': """
阅读论文 修改论文摘要 写论文结论 校对学位论文 整理论文框架 订正英文摘要
检索文献 精读文献 整理参考文献 做文献笔记 读研究综述 完成文献综述
准备组会汇报 整理组会提纲 约导师讨论 发给导师审阅 跟进课题 申请研究课题
规划实验设计 跑对照实验 检查实验结果 打扫实验室 预约实验室 采集实验样本
核对样本量 统计样本数据 修改问卷 发放问卷 进行预调查 检查调查数据
制作访谈提纲 整理访谈录音 完成访谈编码 分析质性材料 研究方法讨论 验证研究假设
核对期刊格式 选择目标期刊 投递学刊 阅读学刊新文 准备投稿 修改投稿信
核对作者署名 联系通讯作者 回应审稿人 整理审稿意见 回复审稿意见 修改返修稿
写开题报告 准备开题答辩 模拟毕业答辩 预约答辩时间 修改学位报告 整理研究背景
检查引用格式 校对引用页码 导出引文 写脚注 核对参考书目 阅读方法论
训练模型 导出模型参数 绘制训练曲线 汇总基线结果 调试基线模型 跑消融实验
复现实验结果 复现算法 整理复现脚本 对比算法性能 计算评估指标 分析数据集
运行回归分析 验证回归模型 进行稳健性检验 做假设检验 计算显著性 做统计分析
绘制误差线 统计误差 准备学术海报 参加学术会议 学术交流 整理会议论文
标注语料 清理语料库 检查变量定义 撰写研究计划 总结理论框架 阅读学术专著
核对DOI 更新Zotero条目 查找arXiv预印本 重跑仿真 校验公式推导 取实验器材
"""
}
# Short lists and reminders often name only an object. Train nouns on their
# own so that a different verb (带/拿/买/找) does not hide the useful signal.
SHORT_TASKS = {
    'work': """
合同 发票 工牌 工卡 公章 报销单 工单 客户 报价单 采购单
周报 月报 日报 考勤 打卡 请假 出差 例会 晨会 部门会议
会议纪要 会议记录 会议室 会议材料 参会名单 盖章 财务 工资表 排班表 审批
招标 投标 招聘 面试 入职 离职 对账 报表 供应商 销售额
上班 下班打卡 工位 办公用品 对公账户 业务审批 发货单 报价表 值班 绩效
排期 客服 出差申请 验收单 项目申报 商务接待 工资单 劳动合同 汇报材料 工作证
带报表 带工牌 带公章 带报销单 带会议材料 拿工作证
""",
    'personal': """
麦片 燕麦 牛奶 酸奶 面包 早餐 鸡蛋 水果 咖啡 豆浆
饭盒 水杯 水壶 保温杯 雨伞 带伞 口罩 纸巾 眼镜 钥匙
带药 吃药 买药 喝水 吃饭 买菜 做饭 晚饭 午饭 零食
洗碗 晒衣服 收衣服 倒垃圾 取快递 寄快递 买菜做饭 遛狗 喂猫 铲屎
牙刷 牙膏 毛巾 洗发水 洗衣液 护肤品 换洗衣物 充电宝 身份证 驾照
接娃 接孩子 体检 复诊 挂号 看牙 理发 健身 跑步 回家
带午饭 带水杯 带钥匙 拿饭盒 拿雨伞 拿眼镜
""",
    'research': """
论文 文献 参考文献 期刊 审稿 投稿 返修 组会 导师 课题
实验 实验室 实验样本 样本量 实验数据 实验记录 实验器材 试剂 试管 实验报告
开题 答辩 毕业论文 学位论文 研究计划 研究方法 研究假设 研究综述 文献综述 科研
访谈 问卷 引文 语料库 学术海报 预印本 通讯作者 审稿意见 匿名评审 学术会议
数据集 训练集 测试集 消融实验 对照组 回归分析 统计分析 显著性 效应量 误差线
文献检索 文献笔记 研究设计 抽样 访谈提纲 开题报告 论文初稿 实证研究 调研问卷 研究数据
带实验记录 带试剂 带论文初稿 拿实验器材 拿试管 拿访谈提纲
"""
}
FRAMES = (
    '{}', '记得{}', '今天下午{}。', '下周二之前{}，辛苦啦', '明早九点{}吧',
    '有空的话麻烦你{}，不急', '提醒我后天{}', '请先{}，晚上给我回话',
    '务必在月底前{}，这事很急', '我应该抽空{}', '能帮我{}吗', '周五还需要{}哦',
    '先不聊了，等一下要{}', '下午3:30之前{}，别忘啦', '小陈，别忘了{}',
    '下个月5号得{}', '安排一下时间去{}', '最近需要{}，这周能完成吗',
)


def samples():
    fragments = [(ACTIONS[key] + SHORT_TASKS[key]).split() for key in LABELS]
    assert len({len(f) for f in fragments}) == 1
    assert len(set(sum(fragments, []))) == sum(map(len, fragments))
    return [(pattern.format(action), k) for k, frag in enumerate(fragments)
            for action in frag for pattern in FRAMES]


def sources():
    records, urls, sentences, groups = [], set(), set(), {}
    for label in LABELS:
        file = HERE / f'real-{label}.json'
        subset = json.loads(file.read_text(encoding='utf-8-sig'))
        for r in subset:
            if set(r) != {'url', 'source', 'split', 'excerpt', 'task'} or not all(r.values()):
                raise ValueError(f'Invalid public example in {file}')
            parts = urlsplit(r['url'])
            split = r['split']
            if (parts.scheme not in ('http', 'https') or not parts.hostname
                    or split not in ('train', 'test') or r['url'] in urls):
                raise ValueError(f'Invalid split, URL or duplicate in {file}')
            urls.add(r['url'])
            for group in (parts.hostname, r['source'].strip()):
                if groups.setdefault(group, split) != split:
                    raise ValueError(f'Public source appears on both sides of the split: {group}')
            for field in ('excerpt', 'task'):
                text = r[field].strip()
                if text in sentences:
                    raise ValueError(f'Duplicate text in {file}')
                sentences.add(text)
            records.append(dict(r, label=label))
        n_train = sum(r['split'] == 'train' for r in subset)
        if n_train < 5 or len(subset) - n_train < 3:
            raise ValueError(f'Too few public sources in {file}')
    return records


def grams(message):
    # Ordinal ASCII lowercase and contiguous CJK. Match the .NET implementation.
    words = re.findall(r'[\u4e00-\u9fffa-zA-Z]+', message)
    return {word[i:i+n] for word in map(str.lower, words) for n in (1, 2, 3)
            for i in range(len(word)-n+1)}


def train(rows, official):
    counts = [Counter() for _ in LABELS]
    public = [(grams(msg), label) for msg, label in official]
    public_grams = set().union(*(x for x, _ in public))
    raw = [(grams(msg), label) for msg, label in rows] + public * PUBLIC_WEIGHT
    for features, label in raw:
        counts[label].update(features)
    # A frame and an action can produce spurious features ("记得" + "带…").
    # Only admit grams also seen inside an action or a public training example.
    action_grams = {g for group in (ACTIONS, SHORT_TASKS) for text in group.values()
                    for action in text.split() for g in grams(action)}
    vocab = []
    for word in sorted(action_grams | public_grams):
        freq = [c[word] for c in counts]
        minimum = len(FRAMES) * (2 if len(word) == 1 else 1)
        if word in public_grams and len(word) >= 2:
            minimum = PUBLIC_WEIGHT
        if max(freq) >= minimum and max(freq) >= 0.7 * sum(freq):
            vocab.append(word)
    allowed = set(vocab)
    matrix = [([word for word in sorted(features) if word in allowed], label)
              for features, label in raw]
    weights = {w: [0.0] * 3 for w in vocab}
    rng = random.Random(SEED)
    # Multiclass logistic regression with sparse updates. Single characters get
    # a smaller step to avoid assigning a category based on an isolated surname.
    for epoch in range(10):
        rng.shuffle(matrix)
        step = 0.11 / (1 + 0.3 * epoch)
        for x, y in matrix:
            score = [sum(weights[w][k] for w in x) for k in range(3)]
            prob = [math.exp(s - max(score)) for s in score]
            total = sum(prob)
            residual = [(k == y) - prob[k] / total for k in range(3)]
            for w in x:
                rate = step * (0.10 if len(w) == 1 else 1.0)
                coeff = weights[w]
                for k in range(3):
                    coeff[k] += rate * (residual[k] - 0.008 * coeff[k])
    return {w: tuple(round(v * SCALE) for v in coeff)
            for w, coeff in weights.items() if max(coeff) > 0.02}


def predict(model, msg):
    if not msg or len(msg.encode('utf-16le')) > 4096 * 2:
        return '-'
    x = grams(msg).intersection(model)
    if not any(len(w) > 1 for w in x):
        return '-'
    z = [sum(model[w][k] for w in x) / SCALE for k in range(3)]
    denom = sum(math.exp(v - max(z)) for v in z)
    return LABELS[z.index(max(z))] if 1.0 / denom >= CUTOFF else '-'


def export(model):
    # Each .NET BinaryReader record has a short UTF-8 string, then 3 Int16s.
    packed = bytearray()
    for w, weights in model.items():
        token = w.encode('utf8')
        assert len(token) < 128
        packed.append(len(token))
        packed.extend(token)
        packed.extend(struct.pack('<3h', *weights))
    template = (HERE / 'TaskCategoryModel.cs.in').read_text(encoding='utf-8')
    data = '\n'.join(textwrap.wrap(base64.b64encode(packed).decode('ascii'), 110))
    source = template.replace('@MODEL@', data).replace('@SCALE@', str(SCALE))
    source = source.replace('@CUTOFF@', str(CUTOFF)).replace('@LABELS@', ', '.join(f'"{v}"' for v in LABELS))
    return bytes(packed), source


def public_report(records, model):
    n_train = sum(r['split'] == 'train' for r in records)
    tests = [r for r in records if r['split'] == 'test']
    lines = ['## 公开来源和训练样本', '',
             f'共 {len(records)} 篇可追溯的公开通知、办事指南和服务问答。'
             f'{n_train} 篇用于训练，{len(tests)} 篇仅用于测试。每篇保留一段原文短摘和一条自行归纳的行动项。'
             f'训练中新增 {n_train} 条原文、{n_train} 条人工改写。', '',
             f'每条原文和改写各赋 {PUBLIC_WEIGHT} 倍采样权重，让一篇材料与一个动作的 {len(FRAMES)} 种合成句式等权。'
             '重复采样不增加独立样本数。公开训练文本中出现的二元和三元组可单独进入特征筛选。'
             '测试来源不参与特征选择、权重学习或阈值调整。脚本会检查网址、文字去重，以及机构和主机名跨组重复。', '',
             '| 语料 | 训练文章 | 测试文章 |', '| --- | ---: | ---: |']
    for label in LABELS:
        counts = Counter(r['split'] for r in records if r['label'] == label)
        lines.append(f'| [{DISPLAY[label]}](real-{label}.json) | {counts["train"]} | {counts["test"]} |')
    lines += ['', '### 训练材料原文链接', '']
    for label in LABELS:
        train = [r for r in records if r['split'] == 'train' and r['label'] == label]
        links = [f'[{i} · {r["source"]}]({r["url"]})' for i, r in enumerate(train, 1)]
        lines.append(f'- {DISPLAY[label]}（{len(train)} 篇）　' + '、'.join(links))
    lines += ['', '## 按来源留出的真实材料', '',
              '两组输入来自同一批未见来源，分别统计。每组的分母是文章数。'
              '分类按任务用途人工指定，同一通知在不同使用情境中可能有不同归类。'
              '这些样本不能估计私人聊天场景的准确率。原文见各机构链接，历史内容仅用于模型开发与评估。', '',
              '| 输入 | 条数 | 正确推荐 | 错误推荐 | 放弃推荐 |',
              '| --- | ---: | ---: | ---: | ---: |']
    for field, title in [('excerpt', '公开短摘'), ('task', '改写行动项')]:
        predictions = [predict(model, r[field]) for r in tests]
        correct = sum(p == r['label'] for p, r in zip(predictions, tests))
        abstain = predictions.count('-')
        lines.append(f'| {title} | {len(tests)} | {correct} | {len(tests)-abstain-correct} | {abstain} |')
    lines += ['', '| 测试来源 | 参考类别 | 短摘预测 | 改写预测 |', '| --- | --- | --- | --- |']
    for r in tests:
        lines.append(f'| [{r["source"]}]({r["url"]}) | {DISPLAY[r["label"]]} | '
                     f'{DISPLAY[predict(model, r["excerpt"])]} | {DISPLAY[predict(model, r["task"])]} |')
    return lines + ['']


def report(rows, model, packed, results, records):
    digest = hashlib.sha256(packed).hexdigest()
    lines = [
        '# PinDo 中文任务分类模型', '',
        '从文字添加时，先采用你在看板上明确选中的分类。没有手选时，程序用当前看板做个性化推荐，支持自定义分类。'
        '线索不足时，再用内置小模型推荐工作、个人或科研。都无法确定时，界面会标明沿用的默认选项。'
        '名称、日期、时刻、地点由[通知字段模型](字段提取报告.md)和本机规则处理。', '',
        '## 个性化建议', '',
        '把「带麦片」改到自建的「早餐」并保存。回到「全部」后，输入「明早买麦片」，两个标题去掉时间和常见动作后都留下「麦片」，可以直接复用这个选择。'
        '没有样例时，标题中明确出现的自定义分类名也可以提供线索。', '',
        '- 每次只参考当前看板里仍存在的主任务，包括已经完成的任务。只用标题、分类和选择记录做匹配。自动推荐和未手选的默认分类不作为新的训练样例。'
        '旧任务权重较低，旧版从文字创建且落入「工作」的任务无法区分默认值与手选，因此跳过。手动修改分类并保存后即可使用。',
        '- 同一规范化标题只计一次，最近一次明确手选优先。再检查自定义分类名和旧任务的完整匹配。相似标题按相邻两字的 Dice 系数打分，排除常见套话和纯数字组合。'
        '每类取最高分，加上第二个不同标题得分的 20%。得分至少 0.60 且领先至少 0.12 时才推荐。完全没有共同线索的新词仍可能认不出。',
        '- 历史匹配在本机完成，不生成额外的任务副本或个人模型文件。分类改名后仍按 ID 关联。删除任务或分类后，不再使用这些样例。'
        '开启看板同步时，分类选择标记随任务同步。未开启同步的看板彼此独立。', '',
        '## 内置分类模型', '',
        '`real-personal.json` 的「个人」指生活办事类别，11 条示例来自政府网站、铁路 12306 和高校图书馆等公开资料，'
        '配有人工改写的任务。第三方材料的短摘保留了出处，PinDo 的 MITNC-1.0 许可不涵盖这些原文。再利用时请核对各来源的使用条款。', '',
        '### 如何复现', '',
        '在本目录运行 `python train.py` 重新训练并生成 C# 源码和本报告。'
        '运行 `python train.py --check` 重新计算并比对结果，不覆盖文件。'
        'Windows 可加 `--verify-dotnet` 编译并核对两端预测。使用 Python 3.10 以上标准库，'
        '验证 C# 时需要 .NET Framework 4.8。重新训练后运行 `../安卓/ExportNoticeWeights.ps1` 同步安卓权重，构建 APK 时也会自动同步。', '',
        '- 0.5.6 使用 5 万条不同文本训练分类增量，保留原分类权重，新增 1,742 个特征。开源包提供冻结的 [增量系数](category-extra.tsv)。以下步骤重训基础模型，再加载这些系数。',
        f'- 基础训练数据包括下面的公开材料，以及 {len(rows)//len(FRAMES)} 个手写动作或短语与 {len(FRAMES)} 种句式组成的 {len(rows):,} 条合成短消息，每类 {len(rows)//3:,} 条。程序不会读取个人清单或剪贴板进行训练。',
        '- 例如「带麦片」和「买麦片」都有「麦片」这个特征。只在句式与动作拼接后出现的片段不入词表。每个命中的片段只计一次，将它对三个类别的权重分别相加，再用 softmax 算出分值。短语覆盖有限，不能从「带」推断出任意物品的用途。',
        f'- 字符一至三元组，三分类逻辑回归。训练 10 轮，随机种子 {SEED}，保留 {len(model):,} 个特征。每个系数乘 {SCALE} 后量化为 16 位有符号整数。',
        f'- 内嵌权重及词表共 {len(packed):,} 字节，SHA-256 为 `{digest}`。',
        f'- 没有匹配的二元或三元组，或最高 softmax 分值低于 {CUTOFF} 时放弃推荐。分值未经概率校准。', '',
        *public_report(records, model),
        '## 另行编写的虚构留出集', '',
        'holdout.tsv 的短消息独立编写，模型训练和词表选择都不读取该文件。它与训练集可能共享主题词，'
        '样本少且均为虚构内容，结果无法代表真实消息准确率。多任务、跨领域、陌生简称等容易分错。', '',
        '| 参考类别 | 条数 | 正确推荐 | 错误推荐 | 放弃推荐 |',
        '| --- | ---: | ---: | ---: | ---: |']
    for label in LABELS + ('-',):
        predicted = [y for _, x, y in results if x == label]
        correct = sum(x == label and x != '-' for x in predicted)
        missed = predicted.count('-')
        lines.append(f'| {DISPLAY[label]} | {len(predicted)} | {correct} | {len(predicted)-correct-missed} | {missed} |')
    available = [(x, y) for _, x, y in results if x != '-']
    offered = [(x, y) for x, y in available if y != '-']
    correct = sum(x == y for x, y in offered)
    unknown = [y for _, x, y in results if x == '-']
    lines.extend(['', f'- 有明确类别的 {len(available)} 条中，{correct} 条正确，'
                  f'提供建议 {len(offered)} 条，覆盖率 {len(offered)/len(available):.1%}。'
                  f'给出建议时正确率为 {correct}/{len(offered)}。',
                  f'- 语义不足的 {len(unknown)} 条中，{unknown.count("-")} 条放弃推荐。', '',
                  '### 放弃或错误的分类，以及对模糊消息给出的建议', '',
                  '| 句子 | 参考 | 预测 |', '| --- | --- | --- |'])
    for msg, x, y in results:
        if x != y:
            lines.append(f'| {msg} | {DISPLAY[x]} | {DISPLAY[y]} |')
    return '\n'.join(lines) + '\n'


def verify_dotnet(model, rows):
    # Cross-check compiled inference with an independent Python implementation.
    with tempfile.TemporaryDirectory(dir=HERE) as folder:
        exe = Path(folder) / 'test.exe'
        compiler = Path(os.environ['WINDIR']) / 'Microsoft.NET/Framework64/v4.0.30319/csc.exe'
        subprocess.run([compiler, '/nologo', '/codepage:65001', '/out:' + str(exe), TARGET, HERE / 'CheckModel.cs'], check=True)
        probes = ['', '👍', '工作合同' + 'A' * 4093, '🚲', '整理DOI', '赶快回复', 'one', ' ']
        messages = [s for s, _ in rows] + probes
        blob = b''.join(base64.b64encode(s.encode()) + b'\n' for s in messages)
        result = subprocess.run([exe], input=blob, stdout=subprocess.PIPE, check=True)
        assert result.stdout.decode('ascii').splitlines() == [predict(model, m) for m in messages]
        print(f'Python / .NET predictions agree for {len(messages)} probes.')


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--check', action='store_true')
    parser.add_argument('--verify-dotnet', action='store_true')
    args = parser.parse_args()
    rows = samples()
    records = sources()
    official = [(r[field], LABELS.index(r['label'])) for r in records
                if r['split'] == 'train' for field in ('excerpt', 'task')]
    model = train(rows, official)
    # Frozen additive vocabulary. Keep the original examples and coefficients intact.
    for line in (HERE / 'category-extra.tsv').read_text(encoding='utf-8').splitlines():
        token, a, b, c = line.split('\t')
        if token in model:
            raise ValueError(f'Duplicate feature {token}')
        model[token] = (int(a), int(b), int(c))
    packed, source = export(model)
    held = [(msg, label) for label, msg in (line.split('\t') for line in
            (HERE / 'holdout.tsv').read_text(encoding='utf-8-sig').splitlines() if line)]
    public_tests = [(r[field], r['label']) for r in records
                    if r['split'] == 'test' for field in ('excerpt', 'task')]
    if {m for m, _ in rows + official}.intersection(m for m, _ in held + public_tests):
        raise ValueError('Training and held-out texts overlap')
    results = [(msg, expected, predict(model, msg)) for msg, expected in held]
    summary = report(rows, model, packed, results, records)
    for path, data in [(TARGET, source), (HERE / 'README.md', summary)]:
        if args.check:
            if data != path.read_text(encoding='utf-8'):
                raise SystemExit(f'Stale file {path}')
        else:
            path.write_text(data, encoding='utf-8', newline='\n')
    print(summary)
    if args.verify_dotnet:
        verify_dotnet(model, rows + official + held + public_tests)


if __name__ == '__main__':
    main()
