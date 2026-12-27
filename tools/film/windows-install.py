"""Installs the released app on a GitHub Windows machine the way a person does, and keeps a still of every step.
windows-install.py <setup.exe> <language: en|he|ru> <out folder>   (pip install pywinauto pillow)
Writes NN-name.jpg and steps.json: the still, what is clicked on it, and where."""
import ctypes, json, os, re, subprocess, sys, time, traceback
from pathlib import Path

ctypes.windll.shcore.SetProcessDpiAwareness(2)
from PIL import ImageGrab
from pywinauto import Desktop, keyboard, mouse

setup, lang, out = Path(sys.argv[1]).resolve(), sys.argv[2], Path(sys.argv[3])
out.mkdir(parents=True, exist_ok=True)
steps = []
LANGUAGE = {"en": 0, "ru": 1, "he": 2}[lang]  # the order in the installer's list
FORWARD = re.compile(r"next|install|finish|הבא|התקן|התקנה|סיום|סיים|далее|установить|завершить", re.I)


def snap(name, target=None, click=False):
    time.sleep(0.7)
    file = f"{len(steps):02}-{name}.jpg"
    ImageGrab.grab().save(out / file, quality=93, subsampling=0)
    box = None
    if target is not None:
        r = target.rectangle()
        box = [r.left, r.top, r.width(), r.height()]
    steps.append({"file": file, "name": name, "target": box, "click": click})
    (out / "steps.json").write_text(json.dumps(steps, indent=1), "utf-8")
    print(file, box, flush=True)


def tree(backend):
    for w in Desktop(backend=backend).windows():
        try:
            if not w.is_visible() or not w.window_text(): continue
            print("WINDOW", backend, repr(w.window_text()), w.class_name(), w.rectangle(), flush=True)
            for c in w.descendants()[:60]:
                print("   ", c.friendly_class_name(), c.class_name(), repr(c.window_text())[:80], c.rectangle(), "on" if c.is_enabled() else "off", flush=True)
        except Exception as e: print("   ?", e)


def click(control, name):
    r = control.rectangle()
    mouse.move(coords=(r.mid_point().x, r.mid_point().y))
    snap(name, control, True)
    mouse.click(coords=(r.mid_point().x, r.mid_point().y))


def wait_for(find, seconds, what):
    end = time.time() + seconds
    while time.time() < end:
        try:
            found = find()
            if found: return found
        except Exception: pass
        time.sleep(0.4)
    raise TimeoutError(what)


def top(cls, backend="win32"):
    return next((w for w in Desktop(backend=backend).windows() if w.class_name() == cls and w.is_visible()), None)


def main():
    subprocess.run(["powershell", "-c", "(New-Object -ComObject Shell.Application).MinimizeAll()"])
    # The machine's own message about its paging file is not part of the lesson.
    for _ in range(4):
        for w in Desktop(backend="win32").windows():
            if w.window_text() in ("System Properties", "Performance Options"): w.close()
        time.sleep(1)
    subprocess.run(["reg", "add", r"HKCU\Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced", "/v", "HideIcons", "/t", "REG_DWORD", "/d", "1", "/f"])
    subprocess.run(["taskkill", "/f", "/im", "explorer.exe"])  # Windows starts it again by itself
    time.sleep(8)
    # 150% scaling, as on most laptops: the windows come out sharp when the video zooms in.
    print("scaling", ctypes.windll.user32.SystemParametersInfoW(0x009F, 2, 0, 1))
    time.sleep(4)
    snap("desktop")
    os.startfile(setup)
    mode = wait_for(lambda: next((c for c in Desktop(backend="uia").window(title="Select Setup Install Mode").descendants() if c.class_name() == "CCCommandLink"), None), 90, "install mode")
    click(mode, "for-me")

    dialog = wait_for(lambda: top("TSelectLanguageForm"), 60, "language dialog")
    combo = next(c for c in dialog.descendants() if "ComboBox" in c.class_name())
    snap("language", combo)
    print(combo.item_texts())
    combo.select(LANGUAGE)
    click(next(c for c in dialog.descendants() if "Button" in c.class_name()), "language-ok")

    end = time.time() + 600
    while time.time() < end:
        form = top("TWizardForm")
        if form is None:
            time.sleep(0.5)
            if steps and steps[-1]["name"] == "wizard-finish": break
            continue
        time.sleep(0.8)
        shown = [c for c in form.descendants() if c.is_visible() and c.is_enabled()]
        radios = [c for c in shown if c.class_name() == "TNewRadioButton"]
        if len(radios) == 2 and any(r.is_checked() is False or True for r in radios) and steps[-1]["name"] != "accept":
            tree("win32"); click(radios[0], "accept"); continue
        go = next((c for c in shown if c.class_name() == "TNewButton" and FORWARD.search(c.window_text().replace("&", ""))), None)
        if go is None:
            if steps[-1]["name"] != "installing": snap("installing")
            time.sleep(1); continue
        last = re.search(r"finish|סיום|סיים|завершить", go.window_text().replace("&", ""), re.I)
        if last: tree("win32")
        click(go, "wizard-finish" if last else "wizard-next")
        if last: break

    welcome = wait_for(lambda: next((w for w in Desktop(backend="uia").windows() if "TTRPG.Codex" in w.window_text() and w.is_visible()), None), 60, "launcher")
    time.sleep(3); snap("launcher")
    parts = lambda: [c for c in welcome.descendants() if c.is_visible()]
    for c in parts(): print("   >", c.friendly_class_name(), c.class_name(), repr(c.window_text())[:70], c.rectangle())
    dialog = next((c for c in parts() if c.class_name() == "WelcomeWindow"), welcome)
    if lang != "en":
        box = next(c for c in dialog.descendants() if "ComboBox" in c.friendly_class_name())
        click(box, "launcher-language")
        time.sleep(1); snap("launcher-languages"); tree("uia")
        keyboard.send_keys({"ru": "{DOWN}", "he": "{DOWN 2}"}[lang] + "{ENTER}")
        time.sleep(1.5); snap("launcher-translated")
    host = max((c for c in dialog.descendants() if c.friendly_class_name() == "Button"), key=lambda c: (c.rectangle().width() > 300, -c.rectangle().top))
    click(host, "host")
    for seconds in (4, 8, 12, 20, 30):
        time.sleep(seconds); snap("started")
    tree("uia")


try: main()
except Exception:
    traceback.print_exc(); snap("failed"); tree("win32"); tree("uia"); sys.exit(1)
