"""Independent zero-variance parity model for the Unity P0 battle trace."""
from __future__ import annotations
from dataclasses import dataclass
from math import floor
from pathlib import Path

ROOT = Path(__file__).resolve().parents[2]
UNITY_TRACE = ROOT / "Temp" / "Parity" / "unity_trace.tsv"
OFFLINE_TRACE = ROOT / "Temp" / "Parity" / "offline_trace.tsv"
DIFF_REPORT = ROOT / "Temp" / "Parity" / "parity_diff.txt"

BASE = {
    "solar_01": ("Solar", 760, 130, 40, 100),
    "solar_02": ("Solar", 830, 115, 50, 85),
    "lunar_01": ("Lunar", 1000, 85, 80, 55),
    "lunar_02": ("Lunar", 960, 92, 70, 65),
    "astral_01": ("Astral", 870, 105, 60, 78),
}
ADJ = ((1, 2), (1, 4), (2, 3), (2, 5), (3, 6), (4, 5), (5, 6))


@dataclass
class Unit:
    side: str
    slot: int
    uid: str
    element: str
    hp: int
    attack: int
    defense: int
    speed: int
    energy: int = 0
    links: int = 0
    link_bonus: float = 0.0

    @property
    def alive(self):
        return self.hp > 0


def fmt(value: float) -> str:
    return f"{value:.6f}"


def scaled(uid: str, side: str, slot: int, level: int, scale: float) -> Unit:
    element, hp, attack, defense, speed = BASE[uid]
    growth = 1.0 + 0.12 * (level - 1)
    def stat(value):
        return floor(floor(value * growth) * scale)
    return Unit(side, slot, uid, element, stat(hp), stat(attack), stat(defense), speed)


def link_set(team: list[Unit], enabled: bool):
    previous = {(a.slot, b.slot) for a in team for b in team if a.slot < b.slot and
                (a.slot, b.slot) in ADJ and a.alive and b.alive and a.element == b.element and enabled}
    for unit in team:
        unit.links = sum(unit.slot in edge for edge in previous) if unit.alive else 0
        unit.link_bonus = unit.links * 0.20
    return previous


def relation(attacker: str, defender: str):
    counters = {"Solar": "Lunar", "Lunar": "Astral", "Astral": "Solar"}
    if counters[attacker] == defender:
        return "Advantage", 1.5
    if attacker == defender:
        return "Neutral", 1.0
    return "Countered", 0.75


def target(team: list[Unit]):
    living = [u for u in team if u.alive]
    front = sorted((u for u in living if u.slot <= 3), key=lambda u: u.slot)
    return front[0] if front else sorted(living, key=lambda u: u.slot)[0]


def simulate():
    player = [scaled("solar_01", "Player", 1, 4, 1.0), scaled("solar_02", "Player", 2, 4, 1.0),
              scaled("lunar_01", "Player", 4, 4, 1.0)]
    enemy = [scaled("lunar_01", "Enemy", 1, 4, .95), scaled("lunar_02", "Enemy", 2, 4, .95),
             scaled("astral_01", "Enemy", 3, 4, .95)]
    p_links = link_set(player, True)
    e_links = link_set(enemy, False)
    out = ["START\t17"]
    for u in player + enemy:
        out.append(f"SNAP\t{u.side}\t{u.slot}\t{u.uid}\t{u.hp}\t{u.attack}\t{u.defense}\t{u.speed}\t0\t{u.links}\t{fmt(u.link_bonus)}")
    for u in player + enemy:
        out.append(f"CHAIN_CHANGE\t0\t{u.side}\t{u.slot}\t{u.links}\t{fmt(u.link_bonus)}")
    p_damage = e_damage = 0
    p_link_damage = 0.0
    outcome = reason = None
    final_turn = 30
    for turn in range(1, 31):
        out.append(f"TURN_START\t{turn}")
        order = sorted([u for u in player + enemy if u.alive], key=lambda u: (-u.speed, u.slot, 0 if u.side == "Player" else 1))
        for actor in order:
            if not actor.alive:
                continue
            foes = enemy if actor.side == "Player" else player
            if not any(u.alive for u in foes):
                break
            victim = target(foes)
            ultimate = actor.energy >= 100
            out.append(f"ACTION\t{turn}\t{actor.side}\t{actor.slot}\t{victim.slot}\t{str(ultimate)}")
            before = actor.energy
            if ultimate:
                actor.energy = 0
            else:
                actor.energy = min(100, actor.energy + (30 if actor.slot == 2 else 25))
            out.append(f"ENERGY\t{turn}\t{actor.side}\t{actor.slot}\t{before}\t{actor.energy}")
            rel, counter = relation(actor.element, victim.element)
            power = 2.0 if ultimate else 1.0
            amount = max(1, floor(actor.attack * power * counter * (1 + actor.link_bonus) * 200.0 / (victim.defense + 200.0)))
            victim.hp = max(0, victim.hp - amount)
            out.append(f"DAMAGE\t{turn}\t{actor.side}\t{actor.slot}\t{victim.slot}\t{amount}\t{victim.hp}\t{str(ultimate)}\t{rel}\t{fmt(actor.link_bonus)}")
            if actor.side == "Player":
                p_damage += amount
                p_link_damage += amount * actor.link_bonus / (1 + actor.link_bonus)
            else:
                e_damage += amount
            if not victim.alive:
                out.append(f"DEATH\t{turn}\t{victim.side}\t{victim.slot}")
                for team, enabled, old in ((player, True, p_links), (enemy, False, e_links)):
                    before_state = {u.slot: (u.links, u.link_bonus) for u in team if u.alive}
                    new = link_set(team, enabled)
                    for edge in sorted(old - new):
                        out.append(f"CHAIN_BREAK\t{turn}\t{team[0].side}\t{edge[0]}\t{edge[1]}")
                    for u in team:
                        if u.alive and before_state.get(u.slot) != (u.links, u.link_bonus):
                            out.append(f"CHAIN_CHANGE\t{turn}\t{u.side}\t{u.slot}\t{u.links}\t{fmt(u.link_bonus)}")
                    if team is player:
                        p_links = new
                    else:
                        e_links = new
            if not any(u.alive for u in enemy):
                outcome, reason, final_turn = "PlayerVictory", "AllEnemiesDefeated", turn
                break
            if not any(u.alive for u in player):
                outcome, reason, final_turn = "PlayerDefeat", "AllPlayersDefeated", turn
                break
        if outcome:
            break
        out.append(f"TURN_END\t{turn}")
    if not outcome:
        outcome, reason = "PlayerDefeat", "TurnLimit"
    contribution = 0.0 if p_damage == 0 else p_link_damage / p_damage
    out.append(f"END\t{final_turn}\t{outcome}\t{reason}\t{p_damage}\t{e_damage}\t{fmt(contribution)}\t{sum(u.alive for u in player)}\t{sum(u.alive for u in enemy)}")
    return out


def main():
    offline = simulate()
    OFFLINE_TRACE.parent.mkdir(parents=True, exist_ok=True)
    OFFLINE_TRACE.write_text("\n".join(offline) + "\n", encoding="utf-8")
    unity = UNITY_TRACE.read_text(encoding="utf-8").splitlines()
    differences = []
    for index in range(max(len(unity), len(offline))):
        left = unity[index] if index < len(unity) else "<missing>"
        right = offline[index] if index < len(offline) else "<missing>"
        if left != right:
            differences.append(f"line {index + 1}\n  Unity : {left}\n  Offline: {right}")
    report = f"Unity events: {len(unity)}\nOffline events: {len(offline)}\nDifferences: {len(differences)}\n"
    if differences:
        report += "\n" + "\n".join(differences[:50]) + "\n"
    DIFF_REPORT.write_text(report, encoding="utf-8")
    print(report, end="")
    raise SystemExit(1 if differences else 0)


if __name__ == "__main__":
    main()
