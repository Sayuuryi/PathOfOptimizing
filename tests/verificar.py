# Confere o otimizador contra o próprio PoB: python -I tests/verificar.py [pasta] [--objetivos dps,ehp]

import argparse
import csv
import json
import math
import os
import re
import subprocess
import sys
import time
import xml.etree.ElementTree as ET

RAIZ = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
MOTOR = os.path.join(RAIZ, "src", "Motor", "bin", "Release", "net10.0", "win-x64", "Motor.exe")
BUILDS_PADRAO = os.path.join(os.path.expanduser("~"), "Documents", "Path of Building", "Builds")

# Tolerância da reconciliação: 0,1% como "totais operacionais" na skill metric-reconciliation
TOLERANCIA = 0.001

# Números que o app mostra e usa nas regras; os demais PlayerStat também são comparados
PRINCIPAIS = ["CombinedDPS", "FullDPS", "TotalEHP", "SecondMinimalMaximumHitTaken", "Life",
              "EnergyShield", "Mana", "Armour", "Evasion", "FireResist", "ColdResist",
              "LightningResist", "ChaosResist", "Str", "Dex", "Int"]


class Motor:
    def __init__(self):
        self.p = subprocess.Popen([MOTOR], stdin=subprocess.PIPE, stdout=subprocess.PIPE,
                                  stderr=subprocess.DEVNULL, text=True, encoding="utf-8", bufsize=1)
        pronto = json.loads(self.p.stdout.readline())
        if pronto.get("tipo") != "pronto":
            raise RuntimeError(pronto)
        self.versao = pronto["versao"]
        self.n = 0

    def cmd(self, comando, **args):
        self.n += 1
        args.update(cmd=comando, id=str(self.n))
        self.p.stdin.write(json.dumps(args) + "\n")
        self.p.stdin.flush()
        while True:
            m = json.loads(self.p.stdout.readline())
            if m.get("tipo") == "resposta":
                if not m["ok"]:
                    raise RuntimeError(f"{comando}: {m['erro']}")
                return m["dados"]

    def fechar(self):
        self.p.stdin.close()
        self.p.wait(10)


def player_stats(xml):
    raiz = ET.fromstring(xml)
    build = raiz.find("Build")
    return {e.get("stat"): float(e.get("value")) for e in build.findall("PlayerStat")}


def gap(a, b):
    if a == b:
        return 0.0
    if a == 0:
        return math.inf
    return (b - a) / abs(a)


def comparar(nome_a, a, nome_b, b, chaves):
    linhas = []
    for k in chaves:
        if k not in a or k not in b:
            continue
        g = gap(a[k], b[k])
        linhas.append({"stat": k, nome_a: a[k], nome_b: b[k], "gap_pct": g * 100 if g != math.inf else 1e9,
                       "dentro": abs(g) <= TOLERANCIA, "principal": k in PRINCIPAIS})
    return linhas


def ganho_valido(objetivo, antes, depois):
    chave = {"dps": "CombinedDPS", "ehp": "TotalEHP", "fulldps": "FullDPS", "maxhit": "SecondMinimalMaximumHitTaken"}[objetivo]
    return chave, antes.get(chave, 0), depois.get(chave, 0)


PROTEGIDAS = {
    "dps": "CombinedDPS", "ehp": "TotalEHP", "maxhit": "SecondMinimalMaximumHitTaken", "vida": "Life",
    "es": "EnergyShield", "ward": "Ward", "mana": "Mana", "vidaLivre": "LifeUnreserved", "manaLivre": "ManaUnreserved",
    "regenMana": "ManaRegenRecovery", "armadura": "Armour", "evasao": "Evasion", "bloqueio": "EffectiveBlockChance",
    "bloqueioMagia": "EffectiveSpellBlockChance", "supressao": "EffectiveSpellSuppressionChance",
}


def checar_integridade(antes, depois, saida_antes, saida_depois, objetivo, limite):
    falhas = []
    def exigir(cond, msg):
        if not cond:
            falhas.append(msg)
    exigir(antes["classe"] == depois["classe"] and antes["ascendencia"] == depois["ascendencia"], "classe/ascendência mudou")
    exigir(antes["nodosAscendencia"] == depois["nodosAscendencia"], "nodos de ascendência mudaram")
    exigir(depois["pontosUsados"] <= antes["pontosUsados"], f"pontos: {antes['pontosUsados']} -> {depois['pontosUsados']}")
    exigir(antes["nivel"] == depois["nivel"], f"nível do personagem mudou: {antes['nivel']} -> {depois['nivel']}")
    exigir(antes["itens"] == depois["itens"], "itens equipados mudaram")
    exigir(antes["joias"] == depois["joias"], "joias da árvore mudaram")
    exigir(not depois["desconectados"], f"nodos desconectados: {depois['desconectados']}")
    for elem in ["Fire", "Cold", "Lightning"]:
        k = f"Missing{elem}Resist"
        exigir(saida_depois.get(k, 0) <= saida_antes.get(k, 0), f"{k}: {saida_antes.get(k)} -> {saida_depois.get(k)}")
    for attr in ["Str", "Dex", "Int"]:
        if saida_antes.get(attr, 0) >= saida_antes.get("Req" + attr, 0):
            exigir(saida_depois.get(attr, 0) >= saida_depois.get("Req" + attr, 0),
                   f"{attr} {saida_depois.get(attr)} < requisito {saida_depois.get('Req' + attr)}")
    # Mesma lista de stats protegidas do otimizador (PROTEGIDAS em otimizador.lua)
    fora = {objetivo} | ({"dps"} if objetivo == "fulldps" else set())
    for id_, k in PROTEGIDAS.items():
        base = saida_antes.get(k, 0)
        if id_ not in fora and base > 0:
            queda = (1 - saida_depois.get(k, 0) / base) * 100
            exigir(queda <= limite + 0.1, f"{k} caiu {queda:.2f}% (limite {limite}%)")
    if saida_antes.get("ManaUnreserved", 0) >= 0:
        exigir(saida_depois.get("ManaUnreserved", 0) >= 0, f"mana sem reserva negativa: {saida_depois.get('ManaUnreserved')}")
    chave, a, d = ganho_valido(objetivo, saida_antes, saida_depois)
    exigir(d >= a, f"objetivo {chave} piorou: {a} -> {d}")
    return falhas


def checar_passos(r, objetivo):
    """Cada troca registrada precisa melhorar o objetivo ou a pontuação do modo escolhido."""
    chave = {"dps": "dps", "ehp": "ehp", "fulldps": "fulldps", "maxhit": "maxhit"}[objetivo]
    problemas = []
    for i, t in enumerate(r["trocas"], 1):
        if t["depois"][chave] < t["antes"][chave] * (1 - 1e-9):
            problemas.append(f"troca {i} piorou {chave}: {t['antes'][chave]} -> {t['depois'][chave]}")
        if i > 1 and abs(r["trocas"][i - 2]["depois"][chave] - t["antes"][chave]) > 1e-6 * max(1, t["antes"][chave]):
            problemas.append(f"troca {i}: 'antes' não bate com o 'depois' da troca anterior")
    return problemas


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("pasta", nargs="?", default=BUILDS_PADRAO)
    ap.add_argument("--saida", default=os.path.join(RAIZ, ".claude", "verificacao"))
    ap.add_argument("--objetivos", default="dps,ehp")
    ap.add_argument("--limite", type=float, default=5.0)
    args = ap.parse_args()
    os.makedirs(args.saida, exist_ok=True)

    builds = sorted(f for f in os.listdir(args.pasta) if f.endswith(".xml") and "(otimizada)" not in f)
    motor = Motor()
    print(f"PoB {motor.versao['pob']} | {len(builds)} builds | objetivos {args.objetivos}", flush=True)
    relatorio = {"pob": motor.versao, "tolerancia": TOLERANCIA, "builds": []}
    linhas_csv = []

    for arq in builds:
        caminho = os.path.join(args.pasta, arq)
        xml = open(caminho, encoding="utf-8").read()
        nome = os.path.splitext(arq)[0]
        print(f"\n== {nome}", flush=True)
        item = {"build": nome, "otimizacoes": []}

        # Reconciliação A: o que a janela do PoB salvou x o que o motor calcula
        motor.cmd("carregar_xml", xml=xml, nome=nome)
        saida_orig = motor.cmd("saida")
        integ_orig = motor.cmd("verificar_arvore")
        avisos_orig = motor.cmd("resumo")["avisos"]
        salvo = player_stats(xml)
        linhas = comparar("pob_salvo", salvo, "motor", saida_orig, sorted(salvo))
        fora = [l for l in linhas if not l["dentro"]]
        item["reconciliacaoA"] = {"comparados": len(linhas), "fora": fora,
                                  "desconectados_original": integ_orig["desconectados"]}
        print(f"  A) PoB salvo x motor: {len(linhas)} números, {len(linhas) - len(fora)} dentro de 0,1%", flush=True)
        for l in fora:
            print(f"     fora: {l['stat']}: {l['pob_salvo']} x {l['motor']} ({l['gap_pct']:+.3f}%)", flush=True)
        for l in linhas:
            linhas_csv.append({"verificacao": "A_pob_salvo_x_motor", "build": nome, "objetivo": "",
                               "stat": l["stat"], "valor_a": l["pob_salvo"], "valor_b": l["motor"],
                               "gap_pct": l["gap_pct"], "dentro": int(l["dentro"])})

        for objetivo in args.objetivos.split(","):
            motor.cmd("carregar_xml", xml=xml, nome=nome)
            t0 = time.time()
            r = motor.cmd("otimizar", objetivo=objetivo, perdaMaximaOutra=args.limite)
            tempo = time.time() - t0
            saida_otim = motor.cmd("saida")
            integ_otim = motor.cmd("verificar_arvore")
            xml_otim = motor.cmd("exportar_xml")["xml"]

            # Reconciliação B: estado do motor depois de otimizar x reabrir o XML exportado
            motor.cmd("carregar_xml", xml=xml_otim, nome=nome + " (otimizada)")
            saida_reaberta = motor.cmd("saida")
            linhasB = comparar("motor_otimizado", saida_otim, "reaberto", saida_reaberta, PRINCIPAIS)
            foraB = [l for l in linhasB if not l["dentro"]]
            for l in linhasB:
                linhas_csv.append({"verificacao": "B_otimizado_x_reaberto", "build": nome, "objetivo": objetivo,
                                   "stat": l["stat"], "valor_a": l["motor_otimizado"], "valor_b": l["reaberto"],
                                   "gap_pct": l["gap_pct"], "dentro": int(l["dentro"])})

            falhas = checar_integridade(integ_orig, integ_otim, saida_orig, saida_reaberta, objetivo, args.limite)
            falhas += checar_passos(r, objetivo)
            novos = set(motor.cmd("resumo")["avisos"]) - set(avisos_orig)
            if novos:
                falhas.append(f"avisos novos do PoB: {sorted(novos)}")

            # Robustez: otimizar de novo a build já otimizada não deveria achar muita coisa
            # Os limites valem em relação à build original: ela vai como referência para a 2ª rodada
            r2 = motor.cmd("otimizar", objetivo=objetivo, perdaMaximaOutra=args.limite, saidaReferencia=saida_orig)
            chave, a, d = ganho_valido(objetivo, saida_orig, saida_reaberta)
            extra = r2["depois"][{"CombinedDPS": "dps", "TotalEHP": "ehp", "FullDPS": "fulldps",
                                  "SecondMinimalMaximumHitTaken": "maxhit"}[chave]]
            res = {
                "objetivo": objetivo, "tempo_s": round(tempo, 1), "trocas": len(r["trocas"]),
                "objetivo_antes": a, "objetivo_depois": d, "ganho_pct": (d / a - 1) * 100 if a else None,
                "ehp": [saida_orig.get("TotalEHP"), saida_reaberta.get("TotalEHP")],
                "dps": [saida_orig.get("CombinedDPS"), saida_reaberta.get("CombinedDPS")],
                "reconciliacaoB_fora": foraB, "falhas_integridade": falhas,
                "segunda_rodada_trocas": len(r2["trocas"]),
                "segunda_rodada_ganho_extra_pct": (extra / base2 - 1) * 100 if (base2 := r2["antes"][{"CombinedDPS": "dps", "TotalEHP": "ehp", "FullDPS": "fulldps", "SecondMinimalMaximumHitTaken": "maxhit"}[chave]]) else 0,
            }
            item["otimizacoes"].append(res)
            with open(os.path.join(args.saida, f"{nome} - {objetivo}.xml"), "w", encoding="utf-8") as f:
                f.write(xml_otim)
            print(f"  {objetivo}: {res['trocas']} trocas em {res['tempo_s']} s, {chave} {(res['ganho_pct'] or 0):+.1f}%"
                  f" | B fora de 0,1%: {len(foraB)} | integridade: {'OK' if not falhas else falhas}"
                  f" | 2ª rodada: {res['segunda_rodada_trocas']} trocas, {res['segunda_rodada_ganho_extra_pct']:+.2f}%", flush=True)
            for l in foraB:
                print(f"     B fora: {l['stat']}: {l['motor_otimizado']} x {l['reaberto']} ({l['gap_pct']:+.3f}%)", flush=True)

        relatorio["builds"].append(item)

    motor.fechar()
    with open(os.path.join(args.saida, "verificacao.json"), "w", encoding="utf-8") as f:
        json.dump(relatorio, f, ensure_ascii=False, indent=2)
    with open(os.path.join(args.saida, "reconciliacao.csv"), "w", newline="", encoding="utf-8") as f:
        w = csv.DictWriter(f, fieldnames=list(linhas_csv[0].keys()))
        w.writeheader()
        w.writerows(linhas_csv)
    print(f"\nRelatórios em {args.saida}")


if __name__ == "__main__":
    main()
