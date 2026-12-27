"""Lays every sheet's rows over its columns and checks references: between sheets, into the player's Space Marine 2
(models, clips, sound events, voice takes) and into Risk of Rain 2 (entity state classes). Exit 1 if anything is open.
Usage: python -I builder/preflight.py [Space Marine 2 folder]"""
import sys, os, json, re
HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
from sheets import load, ROOT

S = load()
problems = []
def ids(sheet): return {r['id'] for r in S[sheet]['rows']}

# 1. every row x column cell filled, no undeclared columns, unique ids
for name, sh in S.items():
    cols = sh['columns']; seen = set()
    for r in sh['rows']:
        if r.get('id') in seen: problems.append(f'{name}: duplicate id {r.get("id")}')
        seen.add(r.get('id'))
        for c in cols:
            if c not in r or r[c] is None or r[c] == '': problems.append(f'{name}.{r.get("id")}: unfilled cell "{c}"')
        for k in r:
            if k not in cols: problems.append(f'{name}.{r.get("id")}: column "{k}" not declared')

# 2. references between sheets
sounds = ids('sounds'); hooks = ids('hooks'); skills = ids('skills')
def snd(where, v):
    for x in v.split(','):
        x = x.strip()
        if x != 'none' and x not in sounds: problems.append(f'{where} -> sounds "{x}" missing')
sv = S['survivor']['rows'][0]
for c in ['spawnVoice', 'hurtVoice', 'deathVoice', 'killVoice']: snd(f'survivor.{c}', sv[c])
for r in S['skills']['rows']:
    snd(f'skills.{r["id"]}.sound', r['sound']); snd(f'skills.{r["id"]}.voice', r['voice'])
    if r['slot'] != 'passive' and not r['state'].startswith('TitusDropsIn.States.'): problems.append(f'skills.{r["id"]}: state must be a TitusDropsIn.States class')
    nclips = len(r['clip'].split(','))
    for c in ('clipStrike', 'clipEnd'):
        vals = str(r[c]).split(',')
        if len(vals) not in (1, nclips): problems.append(f'skills.{r["id"]}.{c}: {len(vals)} values for {nclips} clips')
        try: [float(v) for v in vals]
        except ValueError: problems.append(f'skills.{r["id"]}.{c}: "{r[c]}" is not a list of seconds')
    if not (0 < r['clipFadeIn'] <= 1 and 0 < r['clipFadeOut'] <= 1): problems.append(f'skills.{r["id"]}: clip fades must be 0-1 s')
slots = [r['slot'] for r in S['skills']['rows']]
for s in ['passive', 'primary', 'secondary', 'utility', 'special']:
    # passive is one; a skill slot holds one or more variants (the first is the default, the rest are picked in the Loadout)
    if slots.count(s) < 1 or (s == 'passive' and slots.count(s) != 1): problems.append(f'skills: slot {s} appears {slots.count(s)} times')
for r in S['enemies']['rows']:
    for c in ['spawnSound', 'deathSound', 'hitSound', 'stepSound']: snd(f'enemies.{r["id"]}.{c}', r[c])
    if r['category'] not in ('Basic Monsters', 'Minibosses', 'Champions'): problems.append(f'enemies.{r["id"]}.category "{r["category"]}" not a stage category')
for r in S['tyranidActions']['rows']:
    if r['enemy'] not in ids('enemies'): problems.append(f'tyranidActions.{r["id"]}.enemy "{r["enemy"]}" missing')
    if r['mode'] not in ('once', 'hold', 'loop', 'keep'): problems.append(f'tyranidActions.{r["id"]}.mode "{r["mode"]}"')
    if (r['clip'] == 'none') != (r['mode'] == 'keep'): problems.append(f'tyranidActions.{r["id"]}: mode keep goes with clip none')
    snd(f'tyranidActions.{r["id"]}.sound', r['sound'])
for r in S['bolter']['rows']:
    if r['id'] not in skills: problems.append(f'bolter.{r["id"]}: no skills-sheet row of that id')
    for c in ['reloadSound', 'reloadDoneSound', 'reloadVoice']: snd(f'bolter.{r["id"]}.{c}', r[c])
enemyIds = ids('enemies')
for r in S['executions']['rows']:
    sk = next((x for x in S['skills']['rows'] if x['id'] == r['weapon']), None)
    if not sk or sk['slot'] != 'secondary': problems.append(f'executions.{r["id"]}.weapon "{r["weapon"]}" is not a secondary (melee) skill')
    if r['victim'] != 'ANY' and r['victim'] not in enemyIds: problems.append(f'executions.{r["id"]}.victim "{r["victim"]}" not an enemy')
    if not (0 < r['strike'] < r['end']): problems.append(f'executions.{r["id"]}: strike must come before end')
    if (r['victim'] == 'ANY') != (r['victimClip'] == 'none'): problems.append(f'executions.{r["id"]}: victim ANY goes with victimClip none')
for sk in S['skills']['rows']:
    if sk['slot'] == 'secondary' and not any(r['weapon'] == sk['id'] and r['victim'] == 'ANY' for r in S['executions']['rows']):
        problems.append(f'executions: no ANY row for {sk["id"]} (its execution on unpaired victims)')
if not re.fullmatch(r'[A-Z][A-Za-z0-9]*', sv['reloadKey']): problems.append(f'survivor.reloadKey "{sv["reloadKey"]}" is not a Unity KeyCode name')
for r in S['artifacts']['rows']:
    if not (1 <= r['creditMultiplier'] <= 6 and 0.05 <= r['seriesMin'] <= r['seriesMax'] <= 1 and 0.1 <= r['rerollMin'] <= r['rerollMax'] <= 9
            and 0.05 <= r['moneyWaveScale'] <= 1 and r['skipCheap'] in (0, 1) and 6 <= r['waveSize'] <= 60 and 40 <= r['monsterCap'] <= 120 and 1 <= r['maxQuiet'] <= 20):
        problems.append(f'artifacts.{r["id"]}: swarm settings out of range (credit 1-6, series 0.05-1 s, reroll 0.1-9 s, money waves x0.05-1, skipCheap 0/1, wave 6-60, cap 40-120, quiet 1-20 s)')
for r in S['allies']['rows']:
    for c in ['calledVoice', 'killVoice', 'hurtVoice', 'deathVoice', 'rollVoice', 'meleeVoice', 'finisherVoice', 'reloadVoice']: snd(f'allies.{r["id"]}.{c}', r[c])
    if r['meleeOnly'] and r['primary'] != 'none': problems.append(f'allies.{r["id"]}: meleeOnly carries no gun (primary none)')
    if not r['meleeOnly'] and r['primary'] == 'none': problems.append(f'allies.{r["id"]}: primary none only with meleeOnly')
    for c, slot in (('primary', 'primary'), ('secondary', 'secondary')):
        if c == 'primary' and r['meleeOnly']: continue
        sk = next((x for x in S['skills']['rows'] if x['id'] == r[c]), None)
        if not sk or sk['slot'] != slot: problems.append(f'allies.{r["id"]}.{c} "{r[c]}" is not a {slot} skill')
for r in S['beacon']['rows']:
    snd(f'beacon.{r["id"]}.calledSound', r['calledSound'])
    if not (30 <= r['leashDistance'] <= 300 and r['perStage'] in (0, 1, 2)): problems.append(f'beacon.{r["id"]}: leash 30-300 m, perStage 0-2')
if [r['id'] for r in S['beacon']['rows']] != ['VOX_RELAY']: problems.append('beacon: the one row is VOX_RELAY')
for r in S['hooks']['rows']:
    for u in r['uses'].split(','):
        if u not in S: problems.append(f'hooks.{r["id"]}.uses -> sheet "{u}" missing')

# what the enemies shoot: every row a real attack of a real enemy, and every enemy that shoots has its row
def tex_of(spec):
    """'game:name@CxR:frame|v' -> (game, name, frame part); ('none', '', '') for none"""
    if spec == 'none': return 'none', '', ''
    s = spec[:-2] if spec.endswith('|v') else spec
    s, _, f = s.partition('@')
    g, _, n = s.partition(':')
    return g, n, f
attacks = {'main', 'flame', 'laser', 'bomb', 'barrage', 'nova', 'wave', 'plasma', 'plasma_cannon', 'missile', 'krak'}; seenShots = set()
warFx = {r['fx'] for r in S['effects']['rows']}
SHAPES = {'puff', 'plume', 'ring', 'shell', 'bullet', 'ball', 'wake', 'beam', 'arc', 'light', 'shake'}
for r in S['effects']['rows']:
    if r['shape'] not in SHAPES: problems.append(f'effects.{r["id"]}.shape "{r["shape"]}" not one of {sorted(SHAPES)}')
    if r['blend'] != 'glow' and 'part_rs_glow_01' in r['texture']: problems.append(f'effects.{r["id"]}: part_rs_glow_01 has no transparency, it only works as glow (as smoke it is a black square)')
    if r['blend'] not in ('glow', 'smoke', 'plain'): problems.append(f'effects.{r["id"]}.blend "{r["blend"]}"')
    if not (0 < r['life'] <= 5 and 1 <= r['count'] <= 60): problems.append(f'effects.{r["id"]}: life 0-5 s, count 1-60')
for r in S['allyVoices']['rows']:
    for c in ('called', 'attack', 'kill', 'hurt', 'death'): snd(f'allyVoices.{r["id"]}.{c}', r[c])
for r in S['heroSkills']['rows']:
    snd(f'heroSkills.{r["id"]}.sound', r['sound'])
    if r['effect'] != 'none' and r['effect'] not in warFx: problems.append(f'heroSkills.{r["id"]}.effect -> effects "{r["effect"]}" missing')
for r in S['projectiles']['rows']:
    w = f'projectiles.{r["id"]}'
    if r['enemy'] not in enemyIds | {'ALLY'}: problems.append(f'{w}.enemy "{r["enemy"]}" not an enemy')
    if r['attack'] not in attacks: problems.append(f'{w}.attack "{r["attack"]}" not one of {sorted(attacks)}')
    if (r['enemy'], r['attack']) in seenShots: problems.append(f'{w}: a second row for {r["enemy"]} {r["attack"]}')
    seenShots.add((r['enemy'], r['attack']))
    if r['kind'] not in ('shot', 'jet', 'beam', 'wave', 'nova'): problems.append(f'{w}.kind "{r["kind"]}"')
    if r['base'] not in ('single', 'blast', 'stock', 'none'): problems.append(f'{w}.base "{r["base"]}"')
    if r['source'] not in ('sm2', 'dow2'): problems.append(f'{w}.source is sm2 or dow2')
    if r['base'] == 'blast' and not r['blast'] > 0: problems.append(f'{w}: base blast needs a blast radius')
    if r['base'] in ('single', 'blast') and not (10 <= r['speed'] <= 200 and 0 <= r['hitRadius'] <= 2): problems.append(f'{w}: speed 10-200 m/s, hitRadius 0-2 m')
    if not (0 <= r['lifetime'] <= 15 and 1 <= r['burst'] <= 8 and 0 <= r['interval'] <= 1 and 0 <= r['spread'] <= 15): problems.append(f'{w}: lifetime 0-15 s, burst 1-8, interval 0-1 s, spread 0-15 degrees')
    for c in ('fireSound', 'flightSound', 'hitSound'): snd(f'{w}.{c}', r[c])
    if r['modelAxis'].lstrip('-') not in ('x', 'y', 'z'): problems.append(f'{w}.modelAxis "{r["modelAxis"]}"')
    if r['model'] != 'none' and r['model'].split(':')[0] not in ('sm2', 'dow2'): problems.append(f'{w}.model is sm2:<name> or dow2:<path>')
    for c in ('core', 'glow', 'trail', 'smoke', 'flash', 'hit'):
        if c == 'hit' and r[c].startswith('fx:'):
            if r[c][3:] not in warFx: problems.append(f'{w}.hit -> effects "{r[c][3:]}" missing')
            continue
        g, n, f = tex_of(r[c])
        if g not in ('none', 'sm2', 'dow2') or not re.fullmatch(r'(\d+x\d+(:(\d+|anim))?)?', f): problems.append(f'{w}.{c} "{r[c]}" is not game:name@CxR:frame|v')

# 3. state classes named in the code exist
src = ''.join(open(os.path.join(ROOT, 'src', f), encoding='utf-8').read() for f in os.listdir(os.path.join(ROOT, 'src')) if f.endswith('.cs'))
for r in S['skills']['rows']:
    if r['slot'] != 'passive' and ('class ' + r['state'].split('.')[-1]) not in src: problems.append(f'skills.{r["id"]}: class {r["state"]} not in src/')
# (a decompile of Risk of Rain 2: ILSpy's one file per class, a folder per namespace)
decomp = next((d for d in (os.environ.get('ROR2_DECOMP', ''), os.path.join(ROOT, '..', 'ror2-decomp')) if os.path.isdir(d)), None)
if not decomp: print('NOT CHECKED: tyranidActions states (no ror2-decomp folder found)')
else:
    for r in S['tyranidActions']['rows']:
        ns, cls = r['state'].rsplit('.', 1)
        if ns == 'TitusDropsIn.States':   # the mod's own (the Dreadnought's skills)
            if ('class ' + cls) not in src: problems.append(f'tyranidActions.{r["id"]}: class {r["state"]} not in src/')
            continue
        if not os.path.exists(os.path.join(decomp, ns, cls + '.cs')): problems.append(f'tyranidActions.{r["id"]}: {r["state"]} not in Risk of Rain 2')

# 4. the player's Space Marine 2 has every model, clip, sound event and voice take named
sm2 = sys.argv[1] if len(sys.argv) > 1 else r'V:\SteamLibrary\steamapps\common\Space Marine 2'
if os.path.isdir(sm2):
    sys.path.insert(0, os.path.join(ROOT, 'research'))
    import sm2 as sm2files, sndidx, bnk
    sm2files.ROOT = os.path.join(sm2, 'client_pc', 'root', 'paks')
    idx = sm2files.idx()
    clips = {k.rsplit('/', 1)[1][:-5] for k in idx if k.startswith('animation/') and k.endswith('.sani')}
    def clip(where, v):
        for x in v.split(','):
            x = x.strip()
            if x != 'none' and x not in clips: problems.append(f'{where}: clip "{x}" not in Space Marine 2')
    def model(where, v):
        if f'tpl/{v}.tpl/{v}.tpl' not in idx: problems.append(f'{where}: model "{v}" not in Space Marine 2')
    for c in ['model', 'rifleModel', 'swordModel', 'knifeModel', 'pistolModel', 'hammerModel']: model(f'survivor.{c}', sv[c])
    for c in ['idleClip', 'runClip', 'sprintClip', 'airClip', 'runRightClip', 'runBackClip', 'runLeftClip', 'aimClip',
              'pistolIdleClip', 'pistolRunClip', 'pistolRunRightClip', 'pistolRunBackClip', 'pistolRunLeftClip', 'pistolSprintClip', 'pistolAirClip', 'pistolAimClip']:
        clip(f'survivor.{c}', sv[c])
    for r in S['bolter']['rows']: clip(f'bolter.{r["id"]}.reloadClip', r['reloadClip'])
    for r in S['executions']['rows']: clip(f'executions.{r["id"]}.clip', r['clip']); clip(f'executions.{r["id"]}.victimClip', r['victimClip'])
    # icon art: SM2 UI textures read at runtime (textures/ui/<...>/<name>.asset/<name>.pct.resource)
    def uitex(where, base):
        n = base.split('/')[-1]
        if f'{base}.asset/{n}.pct.resource' not in idx: problems.append(f'{where}: UI texture "{base}" not in Space Marine 2')
    for r in S['skills']['rows']: uitex(f'skills.{r["id"]}.iconArt', r['iconArt'])
    for r in S['skins']['rows']: uitex(f'skins.{r["id"]}.insignia', r['insignia'])
    uitex('survivor.insignia', sv['insignia'])
    for r in S['artifacts']['rows']:
        if r['emblem'] != 'none' and not r['emblem'].endswith('.dds'): uitex(f'artifacts.{r["id"]}.emblem', r['emblem'])
    import tpl
    for r in S['allies']['rows']:
        model(f'allies.{r["id"]}.model', r['model']); uitex(f'allies.{r["id"]}.portrait', r['portrait'])
        at = tpl.parse(sm2files.read(f'tpl/{r["model"]}.tpl/{r["model"]}.tpl')) if f'tpl/{r["model"]}.tpl/{r["model"]}.tpl' in idx else None
        if at:
            for c in ['weaponSocket', 'pistolSocket']:
                if sv[c] not in at.namedNames: problems.append(f'allies.{r["id"]}: weapon socket "{sv[c]}" not on {r["model"]}')
    for r in S['beacon']['rows']: model(f'beacon.{r["id"]}.gunship', r['gunship']); model(f'beacon.{r["id"]}.model', r['model']); model(f'beacon.{r["id"]}.bannerModel', r['bannerModel'])
    for r in S['skills']['rows']: clip(f'skills.{r["id"]}.clip', r['clip'])
    import tpl
    rifle = tpl.parse(sm2files.read(f'tpl/{sv["rifleModel"]}.tpl/{sv["rifleModel"]}.tpl'))
    if sv['muzzleNode'] not in rifle.namedNames: problems.append(f'survivor.muzzleNode: node "{sv["muzzleNode"]}" not in {sv["rifleModel"]}')
    pistolT = tpl.parse(sm2files.read(f'tpl/{sv["pistolModel"]}.tpl/{sv["pistolModel"]}.tpl'))
    if sv['pistolMuzzleNode'] not in pistolT.namedNames: problems.append(f'survivor.pistolMuzzleNode: node "{sv["pistolMuzzleNode"]}" not in {sv["pistolModel"]}')
    titusT = tpl.parse(sm2files.read(f'tpl/{sv["model"]}.tpl/{sv["model"]}.tpl'))
    for c in ['weaponSocket', 'pistolSocket']:
        if sv[c] not in titusT.namedNames: problems.append(f'survivor.{c}: node "{sv[c]}" not on {sv["model"]}')
    for r in S['enemies']['rows']:
        if r.get('source', 'sm2') != 'sm2': continue   # Dawn of War II rows: checked against DoW II below
        model(f'enemies.{r["id"]}.model', r['model'])
        for c in ['idleClip', 'runClip', 'sprintClip', 'deathClip', 'hitClip', 'muzzleClip', 'runRightClip', 'runBackClip', 'runLeftClip', 'airClip']: clip(f'enemies.{r["id"]}.{c}', r[c])
        if len(str(r['dirPhase']).split(',')) != 3: problems.append(f'enemies.{r["id"]}.dirPhase: right,back,left')
        import tpl
        t = tpl.parse(sm2files.read(f'tpl/{r["model"]}.tpl/{r["model"]}.tpl')); nodes = set(t.namedNames)
        # weapons held in GUN_R / GUN_L: their 'tip' becomes tipR / tipL
        for c, sock, tip in (('weaponRight', 'GUN_R', 'tipR'), ('weaponLeft', 'GUN_L', 'tipL')):
            if r[c] == 'none': continue
            wn = r[c].split(':')[0]
            if sock not in nodes and not (sock == 'GUN_R' and 'Gun_pose' in nodes): problems.append(f'enemies.{r["id"]}.{c}: no {sock} (or Gun_pose) socket in {r["model"]}')
            try:
                wt = tpl.parse(sm2files.read(f'tpl/{wn}.tpl/{wn}.tpl'))
                if 'tip' in set(wt.namedNames): nodes = nodes | {tip}
            except Exception: problems.append(f'enemies.{r["id"]}.{c}: weapon model "{wn}" not in Space Marine 2')
        nodes = set(nodes); tex = {(s.get('mtl') or {}).get('shadingMtl_Tex', '') for s in t.splits}
        for f in ([] if r['feet'] == 'none' else r['feet'].split(',')):
            if f not in nodes: problems.append(f'enemies.{r["id"]}.feet: node "{f}" not in {r["model"]}')
        for c in ['head', 'chest', 'handL', 'handR', 'muzzle', 'upperRoot']:
            if r[c] != 'none' and r[c] not in nodes: problems.append(f'enemies.{r["id"]}.{c}: node "{r[c]}" not in {r["model"]}')
        if r['muzzleMesh'] != 'none' and r['muzzleMesh'] not in tex: problems.append(f'enemies.{r["id"]}.muzzleMesh: "{r["muzzleMesh"]}" not in {r["model"]}')
        for x in S['tyranidActions']['rows']:
            if x['enemy'] == r['id'] and x['muzzle'] not in ('weapon', 'keep') and x['muzzle'] not in nodes: problems.append(f'tyranidActions.{x["id"]}.muzzle: node "{x["muzzle"]}" not in {r["model"]}')
    for x in S['tyranidActions']['rows']: clip(f'tyranidActions.{x["id"]}.clip', x['clip'])
    for x in S['skills']['rows']:
        if x.get('gadget','none') != 'none': model(f'skills.{x["id"]}.gadget', x['gadget'])
    for r in S['effects']['rows']:
        g, n, _ = tex_of(r['texture'])
        if g == 'sm2' and f'pct/{n}.pct.resource' not in idx: problems.append(f'effects.{r["id"]}.texture "{n}" not in Space Marine 2')
    for r in S['projectiles']['rows']:
        for c in ('core', 'glow', 'trail', 'smoke', 'flash', 'hit'):
            if r[c].startswith('fx:'): continue
            g, n, _ = tex_of(r[c])
            if g == 'sm2' and f'pct/{n}.pct.resource' not in idx: problems.append(f'projectiles.{r["id"]}.{c}: texture "{n}" not in Space Marine 2')
        if r['model'].startswith('sm2:'): model(f'projectiles.{r["id"]}.model', r['model'][4:].split('#')[0])
    banks = {}
    for r in S['sounds']['rows']:
        if r['kind'] == 'dow2': continue   # checked against DoW II below
        if r['kind'] == 'event':
            if r['bank'] not in banks: banks[r['bank']] = bnk.hirc(bnk.load(r['bank']))
            m = bnk.resolve(banks[r['bank']], r['name'])
            if not m: problems.append(f'sounds.{r["id"]}: event "{r["name"]}" plays nothing in {r["bank"]}.bnk')
        else:
            names = [n for n, o, s in sndidx.header(r['media']) if n.startswith(tuple(r['name'].split('|')))]
            if not names: problems.append(f'sounds.{r["id"]}: no voice take "{r["name"]}*" in {r["media"]}')
else:
    problems.append(f'Space Marine 2 not found at {sm2}: pass its folder')

# ---- Dawn of War II enemies (source dow2): their models, wargear and stance in the player's own DoW II install
def _dow2_check():
    rows = [r for r in S['enemies']['rows'] if r.get('source', 'sm2') == 'dow2']
    if not rows: return
    for r in rows:
        if r['source'] not in ('sm2', 'dow2'): problems.append(f'enemies.{r["id"]}.source "{r["source"]}" is sm2 or dow2')
        if not (0.5 <= r['scale'] <= 12): problems.append(f'enemies.{r["id"]}.scale: the scale of a DoW II row is its height in metres (0.5-12)')
        if r['dow2Stance'] == 'none': problems.append(f'enemies.{r["id"]}.dow2Stance: name the stance of the unit')
    try:
        import glob as _g
        sys.path.insert(0, os.path.join(ROOT, 'research', 'dow2'))
        import sga as _sga, havok as _hk
        if not os.path.isdir(_sga.DOW2): print('preflight: Dawn of War II not installed here, its rows unchecked'); return
        idx = {}
        for f in _g.glob(_sga.DOW2 + '/*.sga'):
            try: a = _sga.Sga(f)
            except Exception: continue
            for k in a.entries: idx.setdefault(k.lower().replace(chr(92), '/'), (a, k))
    except Exception as e:
        print('preflight: Dawn of War II rows unchecked:', e); return
    for r in rows:
        for m in [r['model']] + [w for w in r['dow2Wargear'].split('|') if w and w != 'none']:
            if m.lower() not in idx: problems.append(f'enemies.{r["id"]}: "{m}" not in Dawn of War II')
        unit = r['model'].rsplit('/', 1)[0]; name = unit.split('/')[-1]
        stances = {k[len(unit) + 12:].split('/')[0] for k in idx if k.startswith(unit + '/animations/')}
        hk = idx.get(unit + '/' + name + '.hkanim')
        if hk:
            try: stances |= {nm.split(chr(92))[0].lower() for _, nm, _, sz in _hk.hkanim_entries(hk[0].read(hk[1])) if sz}
            except Exception: pass
        if r['dow2Stance'].lower() not in stances: problems.append(f'enemies.{r["id"]}.dow2Stance "{r["dow2Stance"]}" not one of {sorted(stances)}')
_dow2_check()

# ---- the enemies' shots out of Dawn of War II: textures, models, sounds
def _dow2_shots():
    try:
        import glob as _g
        sys.path.insert(0, os.path.join(ROOT, 'research', 'dow2'))
        import sga as _sga
        if not os.path.isdir(_sga.DOW2): print('preflight: Dawn of War II not installed here, its shots and sounds unchecked'); return
        idx = set()
        for f in _g.glob(_sga.DOW2 + '/*.sga') + (_g.glob(os.path.join(os.path.dirname(_sga.DOW2), 'Locale', 'English', '*.sga')) or _g.glob(os.path.join(os.path.dirname(_sga.DOW2), 'Locale', '*', '*.sga'))):
            try: idx |= {k.lower().replace(chr(92), '/') for k in _sga.Sga(f).entries}
            except Exception: continue
    except Exception as e:
        print('preflight: Dawn of War II shots unchecked:', e); return
    for r in S['projectiles']['rows']:
        for c in ('core', 'glow', 'trail', 'smoke', 'flash', 'hit'):
            if r[c].startswith('fx:'): continue
            g, n, _ = tex_of(r[c])
            if g == 'dow2' and f'art/fx/textures/{n}.dds'.lower() not in idx: problems.append(f'projectiles.{r["id"]}.{c}: texture "{n}" not in Dawn of War II')
        if r['model'].startswith('dow2:') and r['model'][5:].lower() not in idx: problems.append(f'projectiles.{r["id"]}.model: "{r["model"][5:]}" not in Dawn of War II')
    sounds2 = [k for k in idx if k.endswith('.fsb')]
    for r in S['sounds']['rows']:
        if r['kind'] != 'dow2': continue
        # prefixes separated by |; a * parts the folder from what the name must hold (Dow2Files.Takes); every one of them must find a file
        for part in r['name'].lower().split('|'):
            head, _, rest = part.partition('*')
            if not any(k.startswith(head) and rest in k[len(head):] for k in sounds2): problems.append(f'sounds.{r["id"]}: no sound "{part}*" in Dawn of War II')
_dow2_shots()

# ---- Customize Titus: slots and pieces
_slots = {r['id'] for r in S['titusSlots']['rows']}
if len(_slots) != len(S['titusSlots']['rows']): problems.append('titusSlots: two rows share an id')
_ids = [r['id'] for r in S['titusArmour']['rows']]
if len(set(_ids)) != len(_ids): problems.append('titusArmour: two rows share an id')
for r in S['titusArmour']['rows']:
    w = f'titusArmour.{r["id"]}'
    if r['id'] == 'DEFAULT': problems.append(f'{w}: DEFAULT is the own piece of each slot')
    if r['slot'] not in _slots: problems.append(f'{w}.slot "{r["slot"]}" is not a titusSlots id')
    if r['source'] not in ('sm2', 'dow2', 'none'): problems.append(f'{w}.source is sm2, dow2 or none')
    if r['yieldTo'] != 'none' and r['yieldTo'] not in _slots: problems.append(f'{w}.yieldTo "{r["yieldTo"]}" is not a slot')
    if r['source'] == 'sm2':
        model(f'{w}.model', r['model'])
        if r['roots'] == 'none': problems.append(f'{w}.roots: name the object groups of the piece')
    if r['source'] == 'dow2':
        if r['fit'] not in ('height', 'box', 'pad', 'back', 'bone', 'follow'): problems.append(f'{w}.fit is height, box, pad, back, bone or follow')
        if r['fit'] == 'follow' and r['fitTo'] not in _ids: problems.append(f'{w}.fitTo: follow needs the id of another piece')
        if r['fitTo'] != 'slot' and r['fit'] != 'bone' and r['fitTo'] not in _ids: problems.append(f'{w}.fitTo "{r["fitTo"]}" is slot or an option id')
        if r['bones'] == 'none' or r['bone'] == 'none': problems.append(f'{w}: bones (DoW II) and bone (Titus) are both needed')
        if r['bone'] not in titusT.namedNames: problems.append(f'{w}.bone "{r["bone"]}" is not a node of {sv["model"]}')
        if not (0.4 <= r['fitScale'] <= 2.5): problems.append(f'{w}.fitScale is 0.4-2.5')
def _titus_dow2():
    rows = [r for r in S['titusArmour']['rows'] if r['source'] == 'dow2']
    try:
        import glob as _g
        sys.path.insert(0, os.path.join(ROOT, 'research', 'dow2'))
        import sga as _sga
        if not os.path.isdir(_sga.DOW2): print('preflight: Dawn of War II not installed here, the DoW II pieces of Titus unchecked'); return
        idx = set()
        for f in _g.glob(_sga.DOW2 + '/*.sga'):
            try: idx |= {k.lower().replace(chr(92), '/') for k in _sga.Sga(f).entries}
            except Exception: continue
    except Exception as e:
        print('preflight: the DoW II pieces of Titus unchecked:', e); return
    for r in S['artifacts']['rows']:
        if r['emblem'].endswith('.dds') and r['emblem'].lower() not in idx: problems.append(f'artifacts.{r["id"]}.emblem "{r["emblem"]}" not in Dawn of War II')
    for r in rows:
        if r['model'].lower() not in idx: problems.append(f'titusArmour.{r["id"]}.model "{r["model"]}" not in Dawn of War II')
_titus_dow2()

for r in S['shop']['rows']:
    if not (r['price'] > 0 and r['cap'] >= 1): problems.append(f'shop.{r["id"]}: price must be above 0 and cap at least 1')
    if not re.fullmatch(r'(SQUAD|TERMINATOR|HERO)_[A-Z0-9_]+|DREADNOUGHT|VENERABLE_DREADNOUGHT|CALGAR', r['id']): problems.append(f'shop.{r["id"]}: not an AllyRegistry id')
if len({r['order'] for r in S['shop']['rows']}) != len(S['shop']['rows']): problems.append('shop: two rows share an order')

total = sum(len(sh['rows']) * len(sh['columns']) for sh in S.values())
if problems:
    for p in problems: print('OPEN', p)
    print(f'preflight: {len(problems)} open of {total} cells'); sys.exit(1)
print(f'preflight clean: {total} cells over {len(S)} sheets, every reference resolves')
