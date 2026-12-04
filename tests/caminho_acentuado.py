# O motor precisa funcionar quando instalado numa pasta com acentos: python -I tests/caminho_acentuado.py

import json
import os
import shutil
import subprocess
import sys
import tempfile

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from verificar import MOTOR  # noqa: E402


def main():
    origem = os.path.dirname(MOTOR)
    destino = os.path.join(tempfile.mkdtemp(), "Otimização São João")
    shutil.copytree(origem, destino)
    try:
        p = subprocess.run([os.path.join(destino, "Motor.exe")], input='{"cmd":"versao","id":"1"}\n',
                           capture_output=True, text=True, encoding="utf-8", timeout=180)
        linhas = [json.loads(l) for l in p.stdout.splitlines() if l.strip()]
        ok = bool(linhas) and linhas[0].get("tipo") == "pronto"
        print("Motor em pasta acentuada: OK" if ok else f"FALHOU: {linhas[:1]} {p.stderr[-500:]}")
        sys.exit(0 if ok else 1)
    finally:
        shutil.rmtree(os.path.dirname(destino), ignore_errors=True)


if __name__ == "__main__":
    main()
