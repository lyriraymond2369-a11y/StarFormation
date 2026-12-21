"""终版校验：分级星链下的五关解法多样性"""
import random
import balance_sim as B
from audit_test import sim as sim_tiered, wr as wr_tiered, TEAMS  # noqa

CFG = dict(B.CFG)
CFG['link_bonus'] = 0.20


def team_scaled(spec, lv, scale=1.0):
    t = B.team(spec, lv)
    if scale != 1.0:
        for u in t:
            u.maxhp = u.hp = round(u.maxhp * scale)
            u.atk = round(u.atk * scale)
            u.dfn = round(u.dfn * scale)
    return t


def sim(ps, plv, es, elv, seed, esc=1.0, tiered=True):
    """带敌方缩放 + 可选分级链的对战"""
    rng = random.Random(seed)
    P = team_scaled(ps, plv, 1.0)
    E = team_scaled(es, elv, esc)
    if tiered:
        from audit_test import links_tiered
        links_tiered(P)
        links_tiered(E)
    else:
        B.links(P, CFG, True)
        B.links(E, CFG, True)
    turns = 0
    while turns < CFG['max_turns']:
        turns += 1
        acts = [(u, 'P') for u in P if u.alive] + [(u, 'E') for u in E if u.alive]
        acts.sort(key=lambda x: (-x[0].spd, x[0].slot, 0 if x[1] == 'P' else 1))
        for u, side in acts:
            if not u.alive:
                continue
            foes = E if side == 'P' else P
            if not any(f.alive for f in foes):
                break
            t = B.target(foes)
            if t is None:
                break
            ult = u.energy >= CFG['energy_max']
            mult = CFG['ult_mult'] if ult else CFG['normal_mult']
            if ult:
                u.energy = 0
            else:
                gain = CFG['energy_per_action'] * (1 + (CFG['center_energy_bonus']
                                                        if u.slot == B.CENTER_SLOT else 0))
                u.energy = min(CFG['energy_max'], u.energy + gain)
            cm = B.counter_mult(u.el, t.el, CFG['up'], CFG['down'])
            base = u.atk * mult * cm * (1 + u.link)
            mit = CFG['def_soft_cap'] / (t.dfn + CFG['def_soft_cap'])
            dmg = max(1.0, base * mit * (1 + rng.uniform(-CFG['variance'], CFG['variance'])))
            t.hp -= dmg
            if t.hp <= 0:
                t.hp = 0
                t.alive = False
                if tiered:
                    from audit_test import links_tiered
                    links_tiered(P)
                    links_tiered(E)
                else:
                    B.links(P, CFG, True)
                    B.links(E, CFG, True)
        if not any(e.alive for e in E):
            return True, turns
        if not any(p.alive for p in P):
            return False, turns
    return False, turns


def wr(ps, plv, es, elv, n=150, **kw):
    w = t = 0
    for s in range(n):
        a, b = sim(ps, plv, es, elv, s, **kw)
        w += a
        t += b
    return w / n, t / n


def auto_layout(ids):
    """启发式摆位：防御高的进前排(1,3)，攻击高的进后排(5,4)"""
    ids = sorted(ids, key=lambda i: -B.SPIRITS[i]['dfn'])
    front = ids[:2]
    back = ids[2:]
    slots = [1, 3][:len(front)] + [5, 4, 6][:len(back)]
    out = []
    for s, i in zip(slots, front + back):
        out.append((s, i))
    # 后排按攻击降序分配 5 优先
    return out


# (关卡, 上阵数, 我方等级, 敌方配置, 敌方等级, 敌方缩放, 候选阵容)
STAGES = [
    ('S1-1', 1, 1, [(1, 'solar_02')], 1, 0.70, [['solar_01']]),
    ('S1-2', 2, 2, [(1, 'solar_02'), (2, 'astral_01')], 2, 0.80,
     [['solar_01', 'lunar_01'], ['solar_01', 'solar_02']]),
    ('S1-3', 3, 3, [(1, 'solar_01'), (2, 'astral_02'), (3, 'lunar_02')], 3, 0.90,
     [['solar_01', 'solar_02', 'lunar_01']]),
    ('S1-4', 3, 4, [(1, 'lunar_01'), (2, 'lunar_02'), (3, 'astral_01')], 4, 0.95,
     [['solar_01', 'solar_02', 'lunar_01'],
      ['solar_01', 'solar_02', 'astral_01'],
      ['solar_01', 'lunar_01', 'astral_01'],
      ['solar_02', 'lunar_01', 'astral_01']]),
    ('S1-5', 3, 5, [(1, 'astral_01'), (2, 'solar_01'), (3, 'lunar_01')], 5, 0.95,
     [['solar_01', 'solar_02', 'lunar_01'],
      ['lunar_01', 'lunar_02', 'solar_01'],
      ['astral_01', 'lunar_01', 'solar_01'],
      ['astral_01', 'astral_02', 'solar_01']]),
]

if __name__ == '__main__':
    for tiered in (False, True):
        print(f'\n########## {"分级链(异10/同20)" if tiered else "基线(仅同属20)"} ##########')
        for name, dep, plv, esp, elv, esc, rosters in STAGES:
            print(f'\n{name} 上阵{dep} 我方Lv{plv} 敌Lv{elv} 缩放{esc}')
            for ids in rosters:
                if dep == 1:
                    lay = [(1, ids[0])]
                elif dep == 2:
                    lay = [(1, ids[0]), (2, ids[1])]
                else:
                    lay = auto_layout(ids)
                r, t = wr(lay, plv, esp, elv, 200, esc=esc, tiered=tiered)
                tag = '可过' if r >= 0.6 else ('勉强' if r >= 0.25 else '不过')
                print(f'   {str(ids):58s} 摆{lay}  {r:5.0%} {t:4.1f}回  {tag}')
