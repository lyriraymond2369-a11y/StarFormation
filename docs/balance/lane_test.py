"""对比目标选择规则对胜率分布的影响：前排优先 vs 按列对位"""
import random
import balance_sim as B

COL = {s: B.SLOT_POS[s][1] for s in B.ALL_SLOTS}
ROW = {s: B.SLOT_POS[s][0] for s in B.ALL_SLOTS}


def tgt_front(foes):
    return B.target(foes)


def tgt_lane(attacker, foes):
    """同列优先，列内前排优先；同列无人则按列距最近、再前排优先。"""
    my_col = COL[attacker.slot]
    cands = [f for f in foes if f.alive]
    if not cands:
        return None

    def key(f):
        dcol = abs(COL[f.slot] - my_col)
        return (dcol, ROW[f.slot], f.slot)

    return min(cands, key=key)


def sim(ps, plv, es, elv, cfg, seed, plinks=True, elinks=False, mode='lane'):
    rng = random.Random(seed)
    P, E = B.team(ps, plv), B.team(es, elv)
    B.links(P, cfg, plinks)
    B.links(E, cfg, elinks)
    dp = 0.0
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
            t = tgt_lane(u, foes) if mode == 'lane' else tgt_front(foes)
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
            if side == 'P':
                dp += dmg
            t.hp -= dmg
            if t.hp <= 0:
                t.hp = 0
                t.alive = False
                B.links(P, cfg, plinks)
                B.links(E, cfg, elinks)
        if not any(e.alive for e in E):
            return True, turns
        if not any(p.alive for p in P):
            return False, turns
    return False, turns


def wr(ps, plv, es, elv, cfg, n=300, PL=True, EL=True, mode='lane'):
    w = t = 0
    for s in range(n):
        a, b = sim(ps, plv, es, elv, cfg, s, PL, EL, mode)
        w += a
        t += b
    return w / n, t / n


TEAMS = {
    '日×3':   [(1, 'solar_01'), (2, 'solar_02'), (4, 'solar_01')],
    '月×3':   [(1, 'lunar_01'), (2, 'lunar_02'), (4, 'lunar_01')],
    '星×3':   [(1, 'astral_01'), (2, 'astral_02'), (4, 'astral_01')],
    '日2月1': [(1, 'solar_01'), (2, 'lunar_01'), (4, 'solar_02')],
    '日月星': [(1, 'solar_01'), (2, 'lunar_01'), (4, 'astral_01')],
    '星日星': [(1, 'astral_01'), (2, 'solar_01'), (4, 'astral_02')],
    '月日星': [(1, 'lunar_01'), (2, 'solar_01'), (4, 'astral_01')],
    '日星月': [(1, 'solar_01'), (2, 'astral_01'), (4, 'lunar_01')],
}
ENEMIES = {
    'E日3':   [(1, 'solar_01'), (2, 'solar_02'), (3, 'solar_01')],
    'E月3':   [(1, 'lunar_01'), (2, 'lunar_02'), (3, 'lunar_01')],
    'E星3':   [(1, 'astral_01'), (2, 'astral_02'), (3, 'astral_01')],
    'E日月星': [(1, 'solar_01'), (2, 'lunar_01'), (3, 'astral_01')],
    'E日星月': [(1, 'solar_01'), (2, 'astral_01'), (3, 'lunar_01')],
}
# 敌人放在 2×3 的 6 格里（3 列各 1 人，前排）
ENEMIES3 = {k: [(1, v[0][1]), (2, v[1][1]), (3, v[2][1])] for k, v in ENEMIES.items()}

if __name__ == '__main__':
    cfg = dict(B.CFG)
    for mode in ('front', 'lane'):
        print(f'\n===== 目标规则 = {mode}（双方均有星链，Lv5）=====')
        print('敌人\\队伍'.ljust(10) + ''.join(t.center(8) for t in TEAMS))
        for en, es in ENEMIES3.items():
            cells = []
            for tn, ts in TEAMS.items():
                r, tt = wr(ts, 5, es, 5, cfg, 250, True, True, mode)
                cells.append(f'{r:.0%}'.center(8))
            print(en.ljust(10) + ''.join(cells))
