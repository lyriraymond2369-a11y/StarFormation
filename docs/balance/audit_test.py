"""审计用：验证「分级星链 + 阵位加成」能否改善混编收益与阵型退化"""
import random
import balance_sim as B

CFG = dict(B.CFG)
CFG['link_bonus'] = 0.20

FRONT = (1, 2, 3)


def apply_slot_bonus(t, front_def=0.0, back_atk=0.0):
    for u in t:
        if u.slot in FRONT:
            u.dfn = round(u.dfn * (1 + front_def))
        else:
            u.atk = round(u.atk * (1 + back_atk))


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


def sim(ps, plv, es, elv, seed, tiered=True, slot=False):
    rng = random.Random(seed)
    P, E = B.team(ps, plv), B.team(es, elv)
    if slot:
        apply_slot_bonus(P, 0.15, 0.15)
        apply_slot_bonus(E, 0.15, 0.15)
    if tiered:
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


def wr(ps, plv, es, elv, n=200, tiered=True, slot=False):
    w = t = 0
    for s in range(n):
        a, b = sim(ps, plv, es, elv, s, tiered, slot)
        w += a
        t += b
    return w / n, t / n


TEAMS = {
    '堆日(2日+月)': [(1, 'solar_01'), (2, 'solar_02'), (4, 'lunar_01')],
    '堆月(2月+日)': [(1, 'lunar_01'), (2, 'lunar_02'), (4, 'solar_01')],
    '堆星(2星+日)': [(1, 'astral_01'), (2, 'astral_02'), (4, 'solar_01')],
    '混编(月日星)': [(1, 'lunar_01'), (2, 'solar_01'), (4, 'astral_01')],
    '混编(星月日)': [(1, 'astral_01'), (2, 'lunar_01'), (4, 'solar_01')],
    '混编(日月星)': [(1, 'solar_01'), (2, 'lunar_01'), (4, 'astral_01')],
}
ENEMIES = {
    'E日+月(前日)': [(1, 'solar_01'), (2, 'lunar_01'), (3, 'lunar_02')],
    'E月+日(前月)': [(1, 'lunar_01'), (2, 'solar_01'), (3, 'solar_02')],
    'E星+月(前星)': [(1, 'astral_01'), (2, 'lunar_01'), (3, 'lunar_02')],
    'E日/月/星':   [(1, 'solar_01'), (2, 'lunar_01'), (3, 'astral_01')],
    'E月/星/日':   [(1, 'lunar_01'), (2, 'astral_01'), (3, 'solar_01')],
}

if __name__ == '__main__':
    for label, tiered, slot in [
        ('基线：仅同属 +20%', False, False),
        ('修正A：分级链（异10/同20）', True, False),
        ('修正B：A + 阵位加成（前+15%防/后+15%攻）', True, True),
    ]:
        print(f'\n===== {label} =====')
        print('敌人'.ljust(16) + ''.join(t.center(15) for t in TEAMS))
        score = {t: 0 for t in TEAMS}
        for en, es in ENEMIES.items():
            cells = []
            for tn, ts in TEAMS.items():
                r, tt = wr(ts, 5, es, 5, 150, tiered, slot)
                cells.append(f'{r:.0%}'.center(15))
                score[tn] += r
            print(en.ljust(16) + ''.join(cells))
        print('5 关累计胜率：' + ' | '.join(f'{k} {v/5:.0%}' for k, v in score.items()))
