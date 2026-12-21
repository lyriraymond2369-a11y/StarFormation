"""Independent zero-variance parity matrix for the Unity battle sandbox."""
from __future__ import annotations
from dataclasses import dataclass
from pathlib import Path
from math import floor

ROOT = Path(__file__).resolve().parents[2]
OUT = ROOT / "Temp" / "Parity"
ADJ = ((1, 2), (1, 4), (2, 3), (2, 5), (3, 6), (4, 5), (5, 6))

SCENARIOS = {
    "enemy_chain": dict(seed=11, turns=30, pc=True, ec=True,
        p=[(1,"p_solar","Solar",900,150,40,100)],
        e=[(1,"e_lunar_1","Lunar",900,90,50,80),(2,"e_lunar_2","Lunar",900,90,50,70)]),
    "ultimate_center": dict(seed=12, turns=6, pc=True, ec=False,
        p=[(2,"p_center","Solar",10000,30,20,100)],
        e=[(1,"e_wall","Lunar",100000,1,1000,1)]),
    "death_chain_break": dict(seed=13, turns=30, pc=True, ec=False,
        p=[(1,"p_glass","Solar",1,10,0,1),(2,"p_link","Solar",1000,10,0,1)],
        e=[(1,"e_killer","Astral",1000,1000,0,100)]),
    "turn_limit": dict(seed=14, turns=30, pc=False, ec=False,
        p=[(1,"p_tank","Solar",1000000,1,100000,10)],
        e=[(1,"e_tank","Solar",1000000,1,100000,10)]),
    "formation_eye": dict(seed=15, turns=5, pc=True, ec=False,
        p=[(1,"p_link","Solar",10000,40,20,90),(2,"p_eye","Solar",10000,40,20,100)],
        e=[(1,"e_wall","Lunar",100000,1,1000,1)]),
}

@dataclass
class Unit:
    side: str; slot: int; uid: str; element: str; max_hp: int; attack: int; defense: int; speed: int
    hp: int = 0; energy: int = 0; links: int = 0; link_bonus: float = 0.0
    def __post_init__(self): self.hp = self.max_hp
    @property
    def alive(self): return self.hp > 0

def fmt(v): return f"{v:.6f}"
def make(side, rows): return [Unit(side, *row) for row in rows]
def relation(a, d):
    counters = {"Solar":"Lunar", "Lunar":"Astral", "Astral":"Solar"}
    if counters[a] == d: return "Advantage", 1.5
    if a == d: return "Neutral", 1.0
    return "Countered", .75

def recalc(team, enabled, old, turn, out, breaks):
    current = {(a.slot,b.slot) for a in team for b in team if a.slot < b.slot and a.alive and b.alive
               and (a.slot,b.slot) in ADJ and a.element == b.element and enabled}
    if breaks:
        for a,b in sorted(old-current): out.append(f"CHAIN_BREAK\t{turn}\t{team[0].side}\t{a}\t{b}")
    for u in team:
        if not u.alive: continue
        count = sum(u.slot in edge for edge in current); bonus = count * .20
        if turn == 0 or u.links != count or abs(u.link_bonus-bonus) > .0000001:
            u.links, u.link_bonus = count, bonus
            out.append(f"CHAIN_CHANGE\t{turn}\t{u.side}\t{u.slot}\t{count}\t{fmt(bonus)}")
    return current

def pick(team):
    front = sorted((u for u in team if u.alive and u.slot <= 3), key=lambda u:u.slot)
    return front[0] if front else sorted((u for u in team if u.alive), key=lambda u:u.slot)[0]

def simulate(s):
    p, e = make("Player",s["p"]), make("Enemy",s["e"]); out=[]
    pl = recalc(p,s["pc"],set(),0,out,False); el = recalc(e,s["ec"],set(),0,out,False)
    initial_chain = out[:]; out=[f"START\t{s['seed']}"]
    for u in p+e:
        out.append(f"SNAP\t{u.side}\t{u.slot}\t{u.uid}\t{u.element}\t{u.max_hp}\t{u.attack}\t{u.defense}\t{u.speed}\t0\t{u.links}\t{fmt(u.link_bonus)}")
    out += initial_chain
    pd=ed=0; pld=eld=0.0; outcome=reason=None; final=s["turns"]
    for turn in range(1,s["turns"]+1):
        out.append(f"TURN_START\t{turn}")
        order=sorted((u for u in p+e if u.alive),key=lambda u:(-u.speed,u.slot,0 if u.side=="Player" else 1))
        for actor in order:
            if not actor.alive: continue
            foes=e if actor.side=="Player" else p
            if not any(u.alive for u in foes): break
            victim=pick(foes); ult=actor.energy>=100
            out.append(f"ACTION\t{turn}\t{actor.side}\t{actor.uid}\t{actor.slot}\t{victim.uid}\t{victim.slot}\t{ult}")
            before=actor.energy
            actor.energy=0 if ult else min(100,actor.energy+(30 if actor.slot==2 else 25))
            out.append(f"ENERGY\t{turn}\t{actor.side}\t{actor.uid}\t{actor.slot}\t{before}\t{actor.energy}")
            rel,counter=relation(actor.element,victim.element); power=2.0 if ult else 1.0
            amount=max(1,floor(actor.attack*power*counter*(1+actor.link_bonus)*200/(victim.defense+200)))
            victim.hp=max(0,victim.hp-amount)
            out.append(f"DAMAGE\t{turn}\t{actor.side}\t{actor.uid}\t{actor.slot}\t{victim.uid}\t{victim.slot}\t{amount}\t{victim.hp}\t{actor.element}\t{victim.element}\t{ult}\t{rel}\t{fmt(actor.link_bonus)}\t1.000000")
            contribution=amount*actor.link_bonus/(1+actor.link_bonus)
            if actor.side=="Player": pd+=amount; pld+=contribution
            else: ed+=amount; eld+=contribution
            if not victim.alive:
                out.append(f"DEATH\t{turn}\t{victim.side}\t{victim.uid}\t{victim.slot}")
                pl=recalc(p,s["pc"],pl,turn,out,True); el=recalc(e,s["ec"],el,turn,out,True)
            if not any(u.alive for u in e): outcome,reason,final="PlayerVictory","AllEnemiesDefeated",turn; break
            if not any(u.alive for u in p): outcome,reason,final="PlayerDefeat","AllPlayersDefeated",turn; break
        if outcome: break
        pl=recalc(p,s["pc"],pl,turn,out,True); el=recalc(e,s["ec"],el,turn,out,True)
        out.append(f"TURN_END\t{turn}")
    if not outcome: outcome,reason="PlayerDefeat","TurnLimit"
    out.append(f"END\t{final}\t{outcome}\t{reason}\t{pd}\t{ed}\t{fmt(pld/pd if pd else 0)}\t{fmt(eld/ed if ed else 0)}\t{sum(u.alive for u in p)}\t{sum(u.alive for u in e)}")
    return out

def main():
    OUT.mkdir(parents=True,exist_ok=True); totals=[]; failed=False
    for name,scenario in SCENARIOS.items():
        offline=simulate(scenario); unity=(OUT/f"unity_{name}.tsv").read_text(encoding="utf-8").splitlines()
        (OUT/f"offline_{name}.tsv").write_text("\n".join(offline)+"\n",encoding="utf-8")
        diffs=[]
        for i in range(max(len(unity),len(offline))):
            left=unity[i] if i<len(unity) else "<missing>"; right=offline[i] if i<len(offline) else "<missing>"
            if left!=right: diffs.append(f"line {i+1}\n  Unity : {left}\n  Offline: {right}")
        report=f"Scenario: {name}\nUnity events: {len(unity)}\nOffline events: {len(offline)}\nDifferences: {len(diffs)}\n"
        if diffs: report+="\n"+"\n".join(diffs[:30])+"\n"; failed=True
        (OUT/f"diff_{name}.txt").write_text(report,encoding="utf-8"); print(report,end="")
        totals.append(f"{name}\t{len(unity)}\t{len(offline)}\t{len(diffs)}")
    (OUT/"parity_matrix_summary.tsv").write_text("scenario\tunity\toffline\tdifferences\n"+"\n".join(totals)+"\n",encoding="utf-8")
    raise SystemExit(1 if failed else 0)

if __name__ == "__main__": main()
