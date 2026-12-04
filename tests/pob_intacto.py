# Prova que o motor não altera nada na pasta do PoB: python -I tests/pob_intacto.py [pasta das builds]

import hashlib
import os
import sys

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from verificar import BUILDS_PADRAO, Motor  # noqa: E402

POB = os.path.join(os.environ["APPDATA"], "Path of Building Community")


def foto(raiz):
    r = {}
    for pasta, _, arquivos in os.walk(raiz):
        for a in arquivos:
            c = os.path.join(pasta, a)
            st = os.stat(c)
            h = hashlib.sha256()
            with open(c, "rb") as f:
                for bloco in iter(lambda: f.read(1 << 20), b""):
                    h.update(bloco)
            r[os.path.relpath(c, raiz)] = (st.st_size, st.st_mtime_ns, h.hexdigest())
    return r


def diferencas(antes, depois):
    saida = []
    for k in sorted(set(antes) | set(depois)):
        if k not in antes:
            saida.append(f"criado: {k}")
        elif k not in depois:
            saida.append(f"apagado: {k}")
        elif antes[k] != depois[k]:
            a, d = antes[k], depois[k]
            o_que = "conteúdo" if a[2] != d[2] else ("tamanho" if a[0] != d[0] else "data")
            saida.append(f"alterado ({o_que}): {k}")
    return saida


def main():
    pasta = sys.argv[1] if len(sys.argv) > 1 else BUILDS_PADRAO
    builds = sorted(f for f in os.listdir(pasta) if f.endswith(".xml"))
    antes = foto(POB)
    print(f"Foto da pasta do PoB: {len(antes)} arquivos")
    motor = Motor()
    for nome in builds:
        with open(os.path.join(pasta, nome), encoding="utf-8") as f:
            xml = f.read()
        motor.cmd("carregar_xml", xml=xml, nome=nome[:-4])
        motor.cmd("otimizar", objetivo="dps", maxTrocas=1)
        motor.cmd("exportar_xml")
        print(f"  rodou: {nome}")
    bloqueadas = motor.cmd("gravacoes_bloqueadas")
    motor.fechar()
    print(f"Tentativas de gravação do PoB descartadas pelo motor: {len(bloqueadas)}")
    for b in sorted(set(bloqueadas)):
        print("  " + b)
    difs = diferencas(antes, foto(POB))
    for d in difs:
        print("  " + d)
    print("PoB intacto" if not difs else f"FALHOU: {len(difs)} arquivo(s) mudaram na pasta do PoB")
    sys.exit(1 if difs else 0)


if __name__ == "__main__":
    main()
