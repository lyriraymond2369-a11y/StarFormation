"""测试"星链伤害分摊"能否打散集火雪球、让胜率连续"""
import random
import balance_sim as B

CFG = dict(B.CFG)


def sim(ps, plv, es, elv, cfg, seed, split=0.0, plinks=True, elinks=True):
    rng = random.Random(seed)
    P, E = B.team(ps, plv), B.team(es, elv)
    B.links(P, cfg, plinks)
    B.links(E, cfg, elinks)
    turns = 0
    while turns < cfg['max_turns']:
        turns += 1
        acts = [(u, 'P') for u in P if u.alive] + [(u, 'E') for u in E if u.alive]
        acts.sort(key=lambda x: (-x[0].spd, x[0].slot, 0 if x[1] == 'P' else 1))
        for u, side in acts:
            if not u.alive:
                continue
            allies = P if side == 'P' else E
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

            # 星链伤害分摊：链上单位按链强度把部分伤害转给链友
            if split > 0 and t.link > 0:
                mates = [a for a in allies if a.alive and a is not t and a.link > 0]
                if mates:
                    moved = dmg * split
                    dmg -= moved
                    per = moved / len(mates)
                    for m in mates:
                        m.hp -= per
                        if m.hp <= 0:
                            m.hp = 0
                            m.alive = False
                    B.links(P, cfg, plinks)
                    B.links(E, cfg, elinks)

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


def wr(ps, plv, es, elv, cfg, n=200, split=0.0):
    w = t = 0
    for s in range(n):
        a, b = sim(ps, plv, es, elv, cfg, s, split)
        w += a
        t += b
    return w / n, t / n


TEAMS = {
    '日日(链)+月': [(1, 'solar_01'), (2, 'solar_02'), (4, 'lunar_01')],
    '日月星(无链)': [(1, 'solar_01'), (3, 'lunar_01'), (5, 'astral_01')],
    '月月(链)+日': [(1, 'lunar_01'), (2, 'lunar_02'), (4, 'solar_01')],
    '星星(链)+日': [(1, 'astral_01'), (2, 'astral_02'), (3, 'solar_01')],
    '星(无链)+日月': [(1, 'solar_01'), (2, 'lunar_01'), (5, 'astral_01')],
}
ENEMIES = {
    'E日日+月': [(1, 'solar_01'), (2, 'solar_02'), (3, 'lunar_02')],
    'E月月+星': [(1, 'lunar_01'), (2, 'lunar_02'), (3, 'astral_01')],
    'E日月星': [(1, 'solar_01'), (2, 'lunar_01'), (3, 'astral_01')],
}

if __name__ == '__main__':
    for split in (0.0, 0.3, 0.5):
        print(f'\n===== 星链伤害分摊 = {split:.0%}（baseLinkBonus 8%）=====')
        print('敌人\\队伍'.ljust(12) + ''.join(t.center(13) for t in TEAMS))
        for en, es in ENEMIES.items():
            cells = []
            for tn, ts in TEAMS.items():
                r, tt = wr(ts, 5, es, 5, CFG, 150, split)
                cells.append(f'{r:.0%}({tt:.0f})'.center(13))
            print(en.ljust(12) + ''.join(cells))
