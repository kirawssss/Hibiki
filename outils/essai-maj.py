"""Essai de la mise à jour Windows, de bout en bout, avec un faux serveur sur ce PC.
essai-maj.py DOSSIER : contient vieux/, neuf/ et casse/Hibiki.exe compilés avec -p:MajEssai=http://127.0.0.1:8899"""
import hashlib, http.server, json, os, re, shutil, subprocess, sys, threading, time
base = os.path.abspath(sys.argv[1]); bad = 0; state = {}
tag = 'v' + re.search(r'>([\d.]+)</Version>', open(os.path.join(os.path.dirname(os.path.abspath(__file__)), '..', 'Directory.Build.props'), encoding='utf-8').read())[1]
def ok(name, c):
    global bad; bad += not c; print(('ok    ' if c else 'ECHEC ') + name, flush=True)
sha = lambda f: hashlib.sha256(open(f, 'rb').read()).hexdigest() if os.path.exists(f) else None
class H(http.server.BaseHTTPRequestHandler):
    def log_message(self, *a): pass
    def do_GET(self):
        state['hits'].append(self.path); f = state['file']
        if self.path == '/latest':
            d = state.get('digest') or 'sha256:' + sha(f)
            b = json.dumps({'tag_name': tag, 'body': '## New\n- **Updates** inside the app\n---\nInstall help', 'html_url': 'https://example.invalid', 'assets': [{'name': 'Hibiki.exe', 'size': os.path.getsize(f), 'digest': d, 'browser_download_url': 'http://127.0.0.1:8899/Hibiki.exe'}]}).encode()
        else: b = open(f, 'rb').read()
        self.send_response(200); self.send_header('Content-Length', str(len(b))); self.end_headers(); self.wfile.write(b)
srv = http.server.ThreadingHTTPServer(('127.0.0.1', 8899), H); threading.Thread(target=srv.serve_forever, daemon=True).start()
def ps(c): return subprocess.run(['powershell', '-NoProfile', '-Command', c], capture_output=True, text=True).stdout.strip()
def pids(d): return [int(x) for x in ps(f"Get-Process Hibiki,Hibiki.ancien -ErrorAction SilentlyContinue | ? {{ $_.Path -like '{d}\\*' }} | % Id").split()]
def click(d, name, wait=25):
    return 'clic' in ps(f"""Add-Type -AssemblyName UIAutomationClient,UIAutomationTypes; $A=[System.Windows.Automation.AutomationElement]; $T=[System.Windows.Automation.TreeScope]
$c=New-Object System.Windows.Automation.PropertyCondition($A::NameProperty,'{name}'); $fin=(Get-Date).AddSeconds({wait})
while((Get-Date) -lt $fin){{ foreach($p in Get-Process Hibiki -ErrorAction SilentlyContinue | ? {{ $_.Path -like '{d}\\*' -and $_.MainWindowHandle -ne 0 }}){{ $e=$A::FromHandle($p.MainWindowHandle).FindFirst($T::Descendants,$c); if($e){{ $e.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke(); 'clic'; exit }} }}; Start-Sleep -Milliseconds 400 }}""")
def until(f, s):
    t = time.time()
    while time.time() - t < s:
        if f(): return True
        time.sleep(.4)
    return False
def start(name, file, digest=None):
    d = os.path.join(base, 'essai-' + name); shutil.rmtree(d, True); os.makedirs(os.path.join(d, 'donnees')); shutil.copy(os.path.join(base, 'vieux', 'Hibiki.exe'), d)
    json.dump({'Playlists': [{'Id': 'p1', 'Name': 'Ma liste', 'Tracks': [{'Id': 'abcdefghijk', 'Title': 'T', 'Artist': 'A'}]}], 'Settings': {'Crossfade': 9}}, open(os.path.join(d, 'donnees', 'bibliotheque.json'), 'w'))
    state.clear(); state.update(file=file, digest=digest, hits=[]); subprocess.Popen([os.path.join(d, 'Hibiki.exe')], cwd=d); return d
def kept(d):
    m = json.load(open(os.path.join(d, 'donnees', 'bibliotheque.json'), encoding='utf-8')); return m['Playlists'][0]['Name'] == 'Ma liste' and m['Settings']['Crossfade'] == 9
def stop(d):
    for p in pids(d): subprocess.run(['taskkill', '/F', '/PID', str(p)], capture_output=True)
    time.sleep(.6)
vieux, neuf, casse = (os.path.join(base, x, 'Hibiki.exe') for x in ('vieux', 'neuf', 'casse')); journal = lambda d: open(os.path.join(d, 'donnees', 'journal.txt'), encoding='utf-8').read() if os.path.exists(os.path.join(d, 'donnees', 'journal.txt')) else ''

d = start('bonne', neuf); exe = os.path.join(d, 'Hibiki.exe'); anc = os.path.join(d, 'Hibiki.ancien.exe')
ok('le bandeau apparaît et « Installer » répond', click(d, 'Installer')); ok('la nouvelle version est en place', until(lambda: sha(exe) == sha(neuf), 30))
ok('elle tourne, et l\'ancienne est rangée', until(lambda: not os.path.exists(anc) and len(pids(d)) == 1, 40)); ok('bibliothèque et réglages intacts', kept(d)); ok('fichiers temporaires effacés', until(lambda: not os.path.exists(os.path.join(d, 'donnees', 'maj')), 5)); stop(d)

d = start('cassee', casse); exe = os.path.join(d, 'Hibiki.exe'); anc = os.path.join(d, 'Hibiki.ancien.exe')
ok('version cassée : installation lancée', click(d, 'Installer')); ok('   elle prend la place', until(lambda: sha(exe) == sha(casse), 30)); ok('   l\'ancienne revient toute seule', until(lambda: sha(exe) == sha(vieux) and not os.path.exists(anc) and len(pids(d)) == 1, 60)); ok('   bibliothèque intacte', kept(d))
ok('   la version refusée est notée', until(lambda: os.path.exists(os.path.join(d, 'donnees', 'maj-refusee.txt')), 10)); stop(d); state['hits'] = []; subprocess.Popen([exe], cwd=d); ok('   et n\'est plus proposée', until(lambda: '/latest' in state['hits'], 15) and not click(d, 'Installer', 6)); stop(d)

d = start('empreinte', neuf, 'sha256:' + '0' * 64); ok('mauvaise empreinte : rien n\'est proposé', until(lambda: 'empreinte' in journal(d), 20) and not click(d, 'Installer', 4)); ok('   l\'ancienne version reste', sha(os.path.join(d, 'Hibiki.exe')) == sha(vieux)); stop(d)
d = start('plustard', neuf); ok('« Plus tard » répond', click(d, 'Plus tard')); time.sleep(1); ok('   rien n\'est installé', sha(os.path.join(d, 'Hibiki.exe')) == sha(vieux) and len(pids(d)) == 1); stop(d)
print('MISE A JOUR : TOUT EST BON' if not bad else f'{bad} ECHEC(S)'); sys.exit(bad)
