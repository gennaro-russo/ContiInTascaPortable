"""Usa l'app su Windows attraverso la porta di debug di WebView2. Dati inventati."""
import glob, os, subprocess, time, traceback, zipfile
from playwright.sync_api import sync_playwright
from PIL import ImageGrab
from pywinauto import Desktop

E = r"C:\esito"
PWD = "cavallo batteria graffetta corretto"
NUVOLA = r"C:\nuvola\sincro.cit"
os.makedirs(r"C:\nuvola", exist_ok=True)
esiti = []


def ok(nome, cond, extra=""):
    esiti.append(bool(cond))
    print(("OK   " if cond else "NO   ") + nome, extra, flush=True)


def avvia(exe, cartella, **env):
    e = dict(os.environ, CIT_CARTELLA=cartella, CIT_PROVA_FILE=NUVOLA, **env)
    return subprocess.Popen([exe], env=e)


def pagina(p):
    ultimo = None
    for _ in range(45):
        try:
            b = p.chromium.connect_over_cdp("http://127.0.0.1:9333")
            g = b.contexts[0].pages[0]
            g.wait_for_selector(".mud-typography", timeout=20000)
            return b, g
        except Exception as ex:
            ultimo = ex
            time.sleep(1)
    raise RuntimeError(f"pagina non raggiungibile: {ultimo}")


def foto(nome):
    ImageGrab.grab().save(rf"{E}\{nome}.png")


def chiudi(proc):
    t = time.time()
    subprocess.run(["taskkill", "/PID", str(proc.pid)], capture_output=True)
    try:
        proc.wait(25)
        time.sleep(2)
        return time.time() - t
    except subprocess.TimeoutExpired:
        proc.kill()
        return None


def log(c):
    f = os.path.join(c, "errori.log")
    return open(f, encoding="utf8").read()[:3000] if os.path.exists(f) else ""


def testo(proc, frase, secondi=60, clic=False):
    """Cerca un testo nella finestra come farebbe un lettore di schermo: serve per la versione distribuita, senza porta di debug."""
    fine = time.time() + secondi
    while time.time() < fine:
        try:
            for w in Desktop(backend="uia").windows(process=proc.pid) if proc else Desktop(backend="uia").windows(title_re="ContiInTasca.*"):
                for c in w.descendants():
                    if frase.lower() not in (c.window_text() or "").lower():
                        continue
                    if not clic:
                        return True
                    if c.element_info.control_type in ("Button", "Hyperlink"):
                        c.iface_invoke.Invoke()   # funziona anche se il pulsante è fuori dalla parte visibile
                        return True
        except Exception:
            pass
        time.sleep(1)
    return False


def nuovo(g):
    g.get_by_role("button", name="Crea un archivio nuovo").click()
    g.get_by_role("button", name="Sì, crea l'archivio").click()
    g.get_by_text("Per iniziare aggiungi il primo conto").wait_for(timeout=30000)


def vai(g, nome):
    g.locator(".mud-nav-link", has_text=nome).first.click()


def main():
    with sync_playwright() as p:
        # 1) Il pacchetto che viene distribuito, senza ganci di prova
        z = glob.glob(r"docs\update\*windows*.zip")[0]
        d = r"C:\distribuita"
        zipfile.ZipFile(z).extractall(d)
        exe = d + r"\ContiInTascaPortable.exe"
        t = time.time()
        a = avvia(exe, r"C:\d1")
        ok("pacchetto: si apre", testo(a, "Parto da zero"), f"{time.time() - t:.1f}s")
        foto("1-avvio")
        testo(a, "Crea un archivio nuovo", clic=True)
        testo(a, "crea l'archivio", clic=True)
        ok("pacchetto: crea l'archivio", testo(a, "Per iniziare aggiungi"))
        time.sleep(2)
        foto("2-riepilogo")
        ok("pacchetto: archivio cifrato su disco", open(r"C:\d1\archivio\archivio.dat", "rb").read(8) == b"CITLOC01")
        doppia = avvia(exe, r"C:\d1")
        ok("pacchetto: la seconda copia si ferma con un avviso", testo(doppia, "già aperta", 30))
        foto("3-seconda-copia")
        doppia.kill()
        s = chiudi(a)
        ok("pacchetto: si chiude", s is not None, f"{s}")
        a = avvia(exe, r"C:\d1")
        ok("pacchetto: riapre l'archivio", testo(a, "Per iniziare aggiungi"))
        chiudi(a)
        print(log(r"C:\d1"))

        # 2) Sincronizzazione fra due «PC» con la versione di prova
        exe = r"C:\prova\ContiInTascaPortable.exe"
        a = avvia(exe, r"C:\a")
        b, g = pagina(p)
        nuovo(g)
        ok("menu sempre visibile", g.locator(".mud-drawer--open").count() == 1)
        ok("niente barra da telefono", g.locator(".cit-tasti").count() == 0)
        vai(g, "Backup e sincronizzazione")
        g.get_by_label("Password del file (almeno 12 caratteri)").fill(PWD)
        g.get_by_role("button", name="Scegli la cartella").click()
        g.get_by_text("Ultima volta:").wait_for(timeout=30000)
        time.sleep(1)
        foto("4-sincro")
        ok("sincro: file creato", os.path.getsize(NUVOLA) > 1000)
        ok("sincro: copia del giorno", len(glob.glob(r"C:\nuvola\Copie automatiche\ContiInTasca-copia-*.cit")) == 1)
        ok("sincro: copie visibili nella pagina", g.get_by_text("Copie automatiche", exact=True).count() == 1)
        vai(g, "Impostazioni")
        g.get_by_label("Nome", exact=True).fill("Ada")
        g.get_by_label("Cognome").fill("Prova")
        m = os.path.getmtime(NUVOLA)
        g.get_by_role("button", name="Aggiungi").click()
        g.get_by_text("Ada Prova").wait_for()
        foto("5-impostazioni")
        b.close()
        s = chiudi(a)
        ok("sincro: chiudendo invia le modifiche in attesa", s is not None and os.path.getmtime(NUVOLA) > m, f"{s}")
        a = avvia(exe, r"C:\b")
        b, g = pagina(p)
        g.get_by_label("Password del file sincronizzato").fill(PWD)
        g.get_by_role("button", name="Scegli la cartella e collega").click()
        g.get_by_text("Per iniziare aggiungi il primo conto").wait_for(timeout=30000)
        vai(g, "Impostazioni")
        g.get_by_text("Ada Prova").wait_for(timeout=15000)
        ok("sincro: il secondo PC riceve i dati", True)
        ok("sincro: password non in chiaro", PWD not in open(r"C:\b\preferenze.json", encoding="utf8").read())
        b.close()
        chiudi(a)
        print(log(r"C:\a"), log(r"C:\b"))

        # 3) Aggiornamento: la versione di prova si sostituisce con quella distribuita e si riavvia
        prima = os.path.getsize(exe)
        a = avvia(exe, r"C:\a", CIT_PROVA_ZIP=os.path.abspath(z))
        a.wait(90)
        time.sleep(10)
        ok("aggiornamento: riparte da sola con i dati", testo(None, "Per iniziare aggiungi"))
        testo(None, "Impostazioni", clic=True)
        ok("aggiornamento: dati intatti", testo(None, "Ada Prova", 20))
        foto("6-dopo-aggiornamento")
        dopo = os.path.getsize(exe)
        ok("aggiornamento: exe sostituito", dopo == os.path.getsize(d + r"\ContiInTascaPortable.exe"), f"{prima} -> {dopo}")
        ok("aggiornamento: file vecchi tolti", not glob.glob(r"C:\prova\**\*.vecchio", recursive=True))
        print(log(r"C:\a"))


try:
    main()
except Exception:
    esiti.append(False)
    traceback.print_exc()
    foto("errore")
    for c in (r"C:\d1", r"C:\a", r"C:\b"):
        print(c, log(c))
print("TOTALE", sum(esiti), "/", len(esiti))
subprocess.run(["taskkill", "/F", "/IM", "ContiInTascaPortable.exe"], capture_output=True)
