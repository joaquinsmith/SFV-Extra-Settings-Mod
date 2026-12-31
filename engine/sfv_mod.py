"""SFV Extra Settings Mod: attaches sfv_mod.js to the game. A single process for everything.

Usage:  pythonw sfv_mod.py controls=1 charge=1 costumes=1 me=1 color=1 stages=1
Log:    %LOCALAPPDATA%\\SFV Extra Settings Mod\\mod.log  (copy in logs\\mod.log)
It modifies no game file: everything happens in memory and is gone when the game closes.
"""
import ctypes, ctypes.wintypes as W, datetime, json, os, sys, time

HERE = os.path.dirname(os.path.abspath(__file__))
ROOT = os.path.dirname(HERE)
LOCAL = os.path.join(os.environ.get('LOCALAPPDATA', HERE), 'SFV Extra Settings Mod')
LOGS = [os.path.join(LOCAL, 'mod.log'), os.path.join(ROOT, 'logs', 'mod.log')]

# ---- settings you can change ----
KEEP_COSTUME = 0.35       # chance that the rival keeps the costume the game gave it
PRESS_MEMORY = 15       # frames that LB / LT is remembered if the move cannot come out yet
EX_WINDOW = 2              # frames allowed between LB and X / A for the EX version (0 = only at the same time)
# ---------------------------------

PROLOGUES = {
    'tick': [72, 141, 129, 224, 7, 0, 0, 195],
    'packet': [76, 139, 65, 40, 76, 139, 202, 77, 133, 192], 'online': [72, 139, 81, 40, 51, 192, 139, 200],
    'selector': [64, 86, 87, 65, 84, 65, 85, 65, 87, 72, 129, 236, 112, 1, 0, 0],
    'held': [72, 99, 129, 148, 2, 0, 0, 76, 141, 20, 128, 51, 192], 'released': [69, 133, 192, 116, 27, 72, 99, 129, 148, 2, 0, 0],
    'stage': [73, 139, 207, 232, 219, 83, 134, 1, 139, 72, 40, 137, 77, 216], 'arcadeRun': [72, 137, 92, 36, 16, 72, 137, 116, 36, 24, 87, 72, 131, 236, 32]}


def log(msg):
    line = datetime.datetime.now().strftime('%Y-%m-%d %H:%M:%S') + '  ' + msg + '\n'
    for path in LOGS:
        try:
            os.makedirs(os.path.dirname(path), exist_ok=True)
            with open(path, 'a', encoding='utf-8') as f:
                f.write(line)
        except OSError:
            pass


def excluded():
    """excluded_costumes.txt: one line per costume, e.g.  RYU 06   (# = comment)"""
    s = set()
    try:
        for l in open(os.path.join(ROOT, 'excluded_costumes.txt'), encoding='utf-8'):
            p = l.split('#')[0].split()
            if len(p) == 2:
                s.add((p[0].upper(), p[1].upper()))
    except OSError:
        pass
    return s


def turned_off():
    """What is off in the launcher's COSTUMES screen, plus whatever excluded_costumes.txt has not imported yet."""
    off, turned_on, imported = set(), set(), set()
    try:
        for l in open(os.path.join(LOCAL, 'costume_choices.txt'), encoding='utf-8-sig'):
            p = l.split()
            if len(p) == 3:
                {'off': off, 'unnamed': turned_on, 'imported': imported}.get(p[0], set()).add((p[1].upper(), p[2].upper()))
    except OSError:
        pass
    return off | (excluded() - imported), turned_on


def stages():
    """Codes turned on in the launcher's STAGES screen."""
    try:
        all = [e['c'] for e in json.load(open(os.path.join(HERE, 'stages.json'), encoding='utf-8'))]
    except (OSError, ValueError, KeyError) as e:
        log('Stages: ' + repr(e))
        return []
    off = set()
    try:
        for l in open(os.path.join(LOCAL, 'stage_choices.txt'), encoding='utf-8-sig'):
            p = l.split()
            if len(p) == 2 and p[0] == 'off':
                off.add(p[1].upper())
    except OSError:
        pass
    return [c for c in all if c not in off]


def configuration(op):
    off, turned_on = turned_off()
    # costumes.json: {code: {name, costumes: [{i: index, c: folder, n: colors, g: group, t: name, ok: confirmed}]}}
    data = json.load(open(os.path.join(HERE, 'costumes.json'), encoding='utf-8'))
    costumes = {c: [[t['i'], t['c'], t['n']] for t in p['costumes']] for c, p in data.items()}
    off |= {(c, t['c']) for c, p in data.items() for t in p['costumes'] if not t['ok']} - turned_on      # unnamed: off unless turned on
    on = lambda k: op.get(k, '0') == '1'
    return {'controls': on('controls'), 'charge': on('charge'), 'costumes': on('costumes'), 'myCostumes': on('me'),
            'stages': on('stages'), 'stageList': stages(),
            'costumeList': {c: [t for t in l if (c, t[1].upper()) not in off] for c, l in costumes.items()},
            'baseCostume': {c: l[0] for c, l in costumes.items()}, 'randomColor': op.get('color', '1') == '1',
            'keepCostume': KEEP_COSTUME,
            'wait': PRESS_MEMORY, 'window': EX_WINDOW}


def code(cfg):
    read = lambda n: open(os.path.join(HERE, n), encoding='utf-8').read()
    return read('assignments.js') + '\n' + read('commands.js') + '\n' + read('sfv_mod.js').replace('__CONFIG__', json.dumps(cfg)).replace('__PROLOGUES__', json.dumps(PROLOGUES))


def wait_for_game(seconds=180):
    """The game is two processes with the same name; the right one owns the 'UnrealWindow' window."""
    u = ctypes.WinDLL('user32')
    u.FindWindowW.restype = W.HWND
    end = time.time() + seconds
    while time.time() < end:
        h = u.FindWindowW('UnrealWindow', None)
        if h and u.IsWindowVisible(W.HWND(h)):
            pid = W.DWORD()
            u.GetWindowThreadProcessId(W.HWND(h), ctypes.byref(pid))
            if pid.value:
                return pid.value
        time.sleep(0.5)
    return None


def hook(pid):
    import frida
    last_error = None
    for attempt in range(12):                       # Frida's temporary file may be busy for a moment
        try:
            return frida.attach(pid)
        except frida.ProcessNotFoundError:
            raise
        except Exception as e:
            last_error = e
            log(f'Attach attempt {attempt + 1}: {e!r}')
            time.sleep(1)
    raise last_error


def main(op, extra_js='', on_load=None):
    log(f'Starting with {os.path.basename(sys.executable)}: {op}')
    pid = wait_for_game()
    if pid is None:
        log('The game did not appear.')
        return 1
    time.sleep(float(op.get('wait', 4)))           # let it finish starting
    session = hook(pid)
    end = []
    session.on('detached', lambda reason, *_: end.append(reason))
    script = session.create_script(code(configuration(op)) + extra_js)
    script.on('message', lambda m, d: log(json.dumps(m.get('payload', m), ensure_ascii=False)))
    script.load()
    log(f'Attached (pid {pid}).')
    if on_load:
        on_load(session, script, end)
    while not end:
        time.sleep(0.5)
    log(f'Game closed ({end[0]}).')
    return 0


if __name__ == '__main__':
    # one copy at a time
    k32 = ctypes.WinDLL('kernel32', use_last_error=True)
    k32.CreateMutexW(None, False, 'SFVExtraSettingsMod_engine')
    if ctypes.get_last_error() == 183:
        log('Another engine was already running: this one closes.')
        sys.exit(0)
    try:
        sys.exit(main(dict(a.split('=', 1) for a in sys.argv[1:] if '=' in a)))
    except SystemExit:
        raise
    except Exception as e:
        log('ERROR ' + repr(e))
        sys.exit(1)
