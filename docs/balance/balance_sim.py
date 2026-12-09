"""
StarFormation 离线数值沙盘 v0.2
用途：验证 2x3 星阵 / 上阵3人 / baseLinkBonus 下，混编与同属性星链的收益差异。
非游戏代码，不进入 Assets/，不参与 Unity 构建。
运行：python balance_sim.py
"""
import random

SLOT_POS = {1: (0, 0), 2: (0, 1), 3: (0, 2), 4: (1, 0), 5: (1, 1), 6: (1, 2)}
FRONT = (1, 2, 3)
BACK = (4, 5, 6)
ALL_SLOTS = (1, 2, 3, 4, 5, 6)
CENTER_SLOT = 2

ADJ = frozenset((a, b) for a in ALL_SLOTS for b in ALL_SLOTS if a < b and
                abs(SLOT_POS[a][0] - SLOT_POS[b][0]) + abs(SLOT_POS[a][1] - SLOT_POS[b][1]) == 1)

COUNTERS = {'solar': 'lunar', 'lunar': 'astral', 'astral': 'solar'}


def counter_mult(a, d, up, down):
    if COUNTERS[a] == d:
        return up
    if COUNTERS[d] == a:
        return down
    return 1.0


# ---- 战力预算守恒：ATK × HP × (1 + DEF/200) ≈ 119000 ----
SPIRITS = {
    'solar_01':  dict(name='日·煌', el='solar',  hp=760,  atk=130, dfn=40, spd=100),
    'solar_02':  dict(name='日·灼', el='solar',  hp=830,  atk=115, dfn=50, spd=85),
    'lunar_01':  dict(name='月·潮', el='lunar',  hp=1000, atk=85,  dfn=80, spd=55),
    'lunar_02':  dict(name='月·渊', el='lunar',  hp=960,  atk=92,  dfn=70, spd=65),
    'astral_01': dict(name='星·芒', el='astral', hp=870,  atk=105, dfn=60, spd=78),
    'astral_02': dict(name='星·轨', el='astral', hp=850,  atk=110, dfn=55, spd=90),
}
GROWTH = 0.12


def stats_at(sid, lv):
    s = SPIRITS[sid]
    f = 1 + GROWTH * (lv - 1)
    return dict(el=s['el'], name=s['name'], hp=round(s['hp'] * f),
                atk=round(s['atk'] * f), dfn=round(s['dfn'] * f), spd=s['spd'], lv=lv)


CFG = dict(
    up=1.5, down=0.75,
    energy_per_action=25, energy_max=100,
    ult_mult=2.0, normal_mult=1.0,
    def_soft_cap=200, variance=0.05, max_turns=30,
    link_bonus=0.08,
    link_counter_guard=0.0,   # 每条链减少受到的克制伤害（可选规则）
    center_energy_bonus=0.20,
)


class U:
    __slots__ = ('slot', 'el', 'name', 'hp', 'maxhp', 'atk', 'dfn', 'spd', 'energy', 'alive', 'link')

    def __init__(self, slot, st):
        self.slot = slot
        self.el = st['el']
        self.name = st['name']
        self.maxhp = self.hp = st['hp']
        self.atk = st['atk']
        self.dfn = st['dfn']
        self.spd = st['spd']
        self.energy = 0
        self.alive = True
        self.link = 0.0


def team(spec, lv):
    return [U(s, stats_at(sid, lv)) for s, sid in spec]


def links(t, cfg, on=True):
    for u in t:
        u.link = 0.0
    if not on:
        return
    for a, b in ADJ:
        ua = next((u for u in t if u.slot == a), None)
        ub = next((u for u in t if u.slot == b), None)
        if ua and ub and ua.alive and ub.alive and ua.el == ub.el:
            ua.link += cfg['link_bonus']
            ub.link += cfg['link_bonus']


def target(foes):
    for s in FRONT:
        for e in foes:
            if e.slot == s and e.alive:
                return e
    for s in BACK:
        for e in foes:
            if e.slot == s and e.alive:
                return e
    return None


def sim(ps, plv, es, elv, cfg, seed, plinks=True, elinks=False):
    rng = random.Random(seed)
    P, E = team(ps, plv), team(es, elv)
    links(P, cfg, plinks)
    links(E, cfg, elinks)
    dp = de = la = 0.0
    turns = 0
    while turns < cfg['max_turns']:
        turns += 1
        acts = [(u, 'P') for u in P if u.alive] + [(u, 'E') for u in E if u.alive]
        acts.sort(key=lambda x: (-x[0].spd, x[0].slot, 0 if x[1] == 'P' else 1))
        for u, side in acts:
            if not u.alive:
                continue
            foes = E if side == 'P' else P
            if not any(f.alive for f in foes):
                break
            t = target(foes)
            if t is None:
                break
            ult = u.energy >= cfg['energy_max']
            mult = cfg['ult_mult'] if ult else cfg['normal_mult']
            if ult:
                u.energy = 0
            else:
                gain = cfg['energy_per_action'] * (1 + (cfg['center_energy_bonus']
                                                        if u.slot == CENTER_SLOT else 0))
                u.energy = min(cfg['energy_max'], u.energy + gain)

            cm = counter_mult(u.el, t.el, cfg['up'], cfg['down'])
            if cm > 1.0:
                cm = 1.0 + (cm - 1.0) * max(0.0, 1 - t.link * (cfg['link_counter_guard'] / cfg['link_bonus']))
            base = u.atk * mult * cm * (1 + u.link)
            mit = cfg['def_soft_cap'] / (t.dfn + cfg['def_soft_cap'])
            dmg = max(1.0, base * mit * (1 + rng.uniform(-cfg['variance'], cfg['variance'])))

            if side == 'P':
                dp += dmg
            else:
                de += dmg
            if u.link > 0:
                la += dmg * (u.link / (1 + u.link))

            t.hp -= dmg
            if t.hp <= 0:
                t.hp = 0
                t.alive = False
                links(P, cfg, plinks)
                links(E, cfg, elinks)

        if not any(e.alive for e in E):
            return True, turns, dp, (la / dp if dp else 0)
        if not any(p.alive for p in P):
            return False, turns, dp, (la / dp if dp else 0)
    return False, turns, dp, (la / dp if dp else 0)


def wr(ps, plv, es, elv, cfg, n=500, plinks=True, elinks=False):
    w = 0
    tt = 0
    lp = 0.0
    cap = 0
    for s in range(n):
        win, turns, _, l = sim(ps, plv, es, elv, cfg, s, plinks, elinks)
        w += win
        tt += turns
        lp += l
        cap += (turns >= cfg['max_turns'])
    return dict(win=w / n, turns=tt / n, link_pct=lp / n, cap=cap / n)


# ---------------- 队伍 ----------------
T = {
    '日×3抱团':  [(1, 'solar_01'), (2, 'solar_02'), (4, 'solar_01')],
    '月×3抱团':  [(1, 'lunar_01'), (2, 'lunar_02'), (4, 'lunar_01')],
    '星×3抱团':  [(1, 'astral_01'), (2, 'astral_02'), (4, 'astral_01')],
    '日×3散开':  [(1, 'solar_01'), (3, 'solar_02'), (5, 'solar_01')],
    '混编1/1/1': [(1, 'solar_01'), (2, 'lunar_01'), (4, 'astral_01')],
    '混编2+1':   [(1, 'solar_01'), (2, 'solar_02'), (4, 'lunar_01')],
}
E = {
    'E1 日×3':     [(1, 'solar_01'), (2, 'solar_02'), (3, 'solar_01')],
    'E2 月×2星×1': [(1, 'lunar_01'), (2, 'lunar_02'), (3, 'astral_01')],
    'E3 日/月/星': [(1, 'solar_01'), (2, 'lunar_01'), (3, 'astral_01')],
}

if __name__ == '__main__':
    print('=== 实验A：固定 Lv5，星链开/关对胜率的影响（隔离星链贡献）===')
    for en, es in E.items():
        for tn, ts in T.items():
            on = wr(ts, 5, es, 5, CFG, 400, plinks=True)
            off = wr(ts, 5, es, 5, CFG, 400, plinks=False)
            print(f'{en:12s} {tn:10s} 链开 {on["win"]:5.0%} (回合{on["turns"]:.1f}) | '
                  f'链关 {off["win"]:5.0%} | Δ{(on["win"]-off["win"])*100:+5.1f}pt | '
                  f'贡献{on["link_pct"]:5.1%} | 超时{on["cap"]:.0%}')
