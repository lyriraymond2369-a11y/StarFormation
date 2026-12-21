"""分级星链实验：相邻即连（异属 +10%），同属额外 +10%（共 +20%）
目的：验证能否让混编不再"零收益"，同时保留同属性的优势。"""
import random
import balance_sim as B

CFG = dict(B.CFG)


def links_tiered(t, edge=0.10, same_extra=0.10):
    for u in t:
        u.link = 0.0
    for a, b in B.ADJ:
        ua = next((u for u in t if u.slot == a), None)
        ub = next((u for u in t if u.slot == b), None)
        if not (ua and ub and ua.alive and ub.alive):
            continue
        g = edge + (same_extra if ua.el == ub.el else 0.0)
        ua.link += g
        ub.link += g


def sim(ps, plv, es, elv, cfg, seed, tiered=True, edge=0.10, same_extra=0.10):
    rng = random.Random(seed)
    P, E = B.team(ps, plv), B.team(es, elv)
    if tiered:
        links_tiered(P, edge, same_extra)
        links_tiered(E, edge, same_extra)
    else:
        B.links(P, cfg, True)
        B.links(E, cfg, True)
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
            t = B.target(foes)
            if t is None:
                break
            ult = u.energy >= cfg['energy_max']
            mult = cfg['ult_mult'] if ult else cfg['normal_mult']
            if ult:
                u.energy = 0
            else:
                gain = cfg['energy_per_action'] * (1 + (cfg['center_energy_bonus']
                                                        if u.slot == B.CENTER_SLOT else 0))
                u.energy = min(cfg['energy_max'], u.energy + gain)
            cm = B.counter_mult(u.el, t.el, cfg['up'], cfg['down'])
            base = u.atk * mult * cm * (1 + u.link)
            mit = cfg['def_soft_cap'] / (t.dfn + cfg['def_soft_cap'])
            dmg = max(1.0, base * mit * (1 + rng.uniform(-cfg['variance'], cfg['variance'])))
            t.hp -= dmg
            if t.hp <= 0:
                t.hp = 0
                t.alive = False
                if tiered:
                    links_tiered(P, edge, same_extra)
                    links_tiered(E, edge, same_extra)
                else:
                    B.links(P, cfg, True)
                    B.links(E, cfg, True)
        if not any(e.alive for e in E):
            return True, turns
        if not any(p.alive for p in P):
            return False, turns
    return False, turns


def wr(ps, plv, es, elv, n=250, **kw):
    w = t = 0
    for s in range(n):
        a, b = sim(ps, plv, es, elv, CFG, s, **kw)
        w += a
        t += b
    return w / n, t / n


# 3 人上阵，禁止重复
TEAMS = {
    '堆日(2日+月)':  [(1, 'solar_01'), (2, 'solar_02'), (4, 'lunar_01')],
    '堆月(2月+日)':  [(1, 'lunar_01'), (2, 'lunar_02'), (4, 'solar_01')],
    '堆星(2星+日)':  [(1, 'astral_01'), (2, 'astral_02'), (4, 'solar_01')],
    '混编(日月星)':  [(1, 'solar_01'), (2, 'lunar_01'), (4, 'astral_01')],
    '混编(星月日)':  [(1, 'astral_01'), (2, 'lunar_01'), (4, 'solar_01')],
    '混编(月日星)':  [(1, 'lunar_01'), (2, 'solar_01'), (4, 'astral_01')],
    '混编(星日月)':  [(1, 'astral_01'), (2, 'solar_01'), (4, 'lunar_01')],
    '堆日(2日+星)':  [(1, 'solar_01'), (2, 'solar_02'), (4, 'astral_01')],
}
ENEMIES = {
    'E日+月(前日)': [(1, 'solar_01'), (2, 'lunar_01'), (3, 'lunar_02')],
    'E月+日(前月)': [(1, 'lunar_01'), (2, 'solar_01'), (3, 'solar_02')],
    'E星+月(前星)': [(1, 'astral_01'), (2, 'lunar_01'), (3, 'lunar_02')],
    'E日/月/星':    [(1, 'solar_01'), (2, 'lunar_01'), (3, 'astral_01')],
    'E月/星/日':    [(1, 'lunar_01'), (2, 'astral_01'), (3, 'solar_01')],
}

if __name__ == '__main__':
    for mode in ('旧规则(仅同属+20%)', '分级(异属+10%/同属+20%)'):
        tiered = '分级' in mode
        print(f'\n===== {mode} =====')
        print('敌人'.ljust(16) + ''.join(t.center(15) for t in TEAMS))
        for en, es in ENEMIES.items():
            cells = []
            for tn, ts in TEAMS.items():
                r, tt = wr(ts, 5, es, 5, 200, tiered=tiered)
                cells.append(f'{r:.0%}({tt:.0f})'.center(15))
            print(en.ljust(16) + ''.join(cells))
