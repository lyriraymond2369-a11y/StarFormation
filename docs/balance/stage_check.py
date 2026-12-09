"""关卡验证：按最终数值表逐关跑胜率，确认预期队伍能过、错误队伍过不去"""
import random
import balance_sim as B

CFG = dict(B.CFG)


def team_scaled(spec, lv, scale=1.0):
    t = B.team(spec, lv)
    if scale != 1.0:
        for u in t:
            u.maxhp = u.hp = round(u.maxhp * scale)
            u.atk = round(u.atk * scale)
            u.dfn = round(u.dfn * scale)
    return t


def sim(ps, plv, es, elv, seed, esc=1.0, plinks=True, elinks=True, boss_hp=1.0, cfg=CFG):
    rng = random.Random(seed)
    P = team_scaled(ps, plv, 1.0)
    E = team_scaled(es, elv, esc)
    if boss_hp != 1.0:                      # Boss：0 号位血量倍率
        e0 = next(u for u in E if u.slot == es[0][0])
        e0.maxhp = e0.hp = round(e0.maxhp * boss_hp)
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
                B.links(P, cfg, plinks)
                B.links(E, cfg, elinks)
        if not any(e.alive for e in E):
            return True, turns
        if not any(p.alive for p in P):
            return False, turns
    return False, turns


def wr(ps, plv, es, elv, n=300, **kw):
    w = t = 0
    for s in range(n):
        a, b = sim(ps, plv, es, elv, s, **kw)
        w += a
        t += b
    return w / n, t / n


# ---------- 最终数值表 ----------
S = B.SPIRITS
def st(sid, lv):
    d = B.stats_at(sid, lv)
    return f"{d['hp']}/{d['atk']}/{d['dfn']}/{d['spd']}"

# 关卡定义：(关卡, 上阵数, 我方等级, 敌方配置, 敌方等级, 敌方缩放, boss倍率, 预期队)
STAGES = [
    ('S1-1', 1, 1, [(1, 'solar_02')], 1, 0.70, 1.0,
     {'预期 日·煌': [(1, 'solar_01')], '错误 月·潮': [(1, 'lunar_01')]}),
    ('S1-2', 2, 2, [(1, 'solar_02'), (2, 'lunar_02')], 2, 0.85, 1.0,
     {'预期 日+月': [(1, 'solar_01'), (2, 'lunar_01')], '同属 日×2': [(1, 'solar_01'), (2, 'solar_01')]}),
    ('S1-3', 3, 3, [(1, 'solar_02'), (2, 'solar_01'), (3, 'solar_02')], 3, 1.00, 1.0,
     {'预期 星×3': [(1, 'astral_01'), (2, 'astral_02'), (4, 'astral_01')],
      '同属 日×3': [(1, 'solar_01'), (2, 'solar_02'), (4, 'solar_01')]}),
    ('S1-4', 3, 4, [(1, 'lunar_01'), (2, 'lunar_02'), (3, 'astral_02')], 4, 1.00, 1.0,
     {'预期 日×3': [(1, 'solar_01'), (2, 'solar_02'), (4, 'solar_01')],
      '混编 日月星': [(1, 'solar_01'), (2, 'lunar_01'), (4, 'astral_01')],
      '星×3': [(1, 'astral_01'), (2, 'astral_02'), (4, 'astral_01')]}),
    ('S1-5', 3, 5, [(1, 'astral_01'), (2, 'solar_01'), (3, 'lunar_01')], 5, 1.00, 2.0,
     {'预期 月×3': [(1, 'lunar_01'), (2, 'lunar_02'), (4, 'lunar_01')],
      '日×3': [(1, 'solar_01'), (2, 'solar_02'), (4, 'solar_01')],
      '星×3': [(1, 'astral_01'), (2, 'astral_02'), (4, 'astral_01')],
      '混编 日月星': [(1, 'solar_01'), (2, 'lunar_01'), (4, 'astral_01')]}),
]

if __name__ == '__main__':
    print('=== 6 只星灵 Lv1~Lv5 属性（HP/ATK/DEF/SPD）===')
    print('id'.ljust(12) + ''.join(f'Lv{l}'.ljust(14) for l in (1, 3, 5)))
    for sid in S:
        print(sid.ljust(12) + ''.join(st(sid, l).ljust(14) for l in (1, 3, 5)))

    print('\n=== 逐关胜率验证（双方均有星链，各 300 场）===')
    for name, dep, plv, esp, elv, esc, boss, tries in STAGES:
        print(f'\n{name}  上阵{dep}  我方Lv{plv}  敌方Lv{elv} 缩放{esc}  Boss血x{boss}')
        for tn, ts in tries.items():
            w, t = wr(ts, plv, esp, elv, 300, esc=esc, boss_hp=boss)
            print(f'   {tn:12s} 胜率 {w:5.0%}  平均 {t:4.1f} 回合')
