# Writes the Customize Titus sheets (titusSlots, titusArmour) and Titus's paint columns; run: py builder/titus_armour_sheet.py
# Writes sheets/titusSlots.json and sheets/titusArmour.json (Titus's armour customisation) and Titus's paint columns.
import json, os, sys
ROOT = os.path.join(os.path.dirname(os.path.abspath(__file__)), '..', 'sheets')
slots = [
 ('helmet', 'Helmet / head', 'helmet,lenses,head_0,_head', 'Titus: bare head'),
 ('torso', 'Torso', 'torso,cuirass,neck,chest,torso_l_gauntlet,torso_r_gauntlet,torso_l_pauldron,torso_r_pauldron', 'Titus: torso'),
 ('pauldronL', 'Left pauldron', 'sholder_armor_L,shoulder_L', 'Titus: left pauldron'),
 ('pauldronR', 'Right pauldron', 'sholder_armor_R,shoulder_R,stamp_R', 'Titus: right pauldron'),
 ('arms', 'Arms / gauntlets', 'hand_,arm_,gauntlet', 'Titus: gauntlets'),
 ('backpack', 'Backpack', 'backpack,jetpack,jumppack', 'Titus: backpack'),
 ('legs', 'Legs / greaves', 'legs,leg_,knee,shin,boot,greave,stamp_leg', 'Titus: greaves'),
 ('tabard', 'Belt / tabard', 'tbrd,tabard,belt,side_plate,back_plate', 'Titus: tabard'),
]
S = {'about': "Titus's armour slots for the Customize Titus menu (character select). match: comma substrings of SM2 object names (checked up the object tree; the longest matching substring wins, a tie goes to the earlier slot) that put a mesh of Titus or a chapter skin in the slot; anything unmatched always shows.",
     'columns': ['id', 'name', 'order', 'match', 'defaultName', 'enabled'],
     'rows': [dict(id=i, name=n, order=k * 10, match=m, defaultName=d, enabled=True) for k, (i, n, m, d) in enumerate(slots)]}
rows = []
def sm2(id, slot, name, model, roots, yieldRoots='none', yieldTo='none', exclude='glass,vanity,_SIM,hair,seal', note='none'):
    rows.append(dict(id=id, slot=slot, name=name, source='sm2', model=model, roots=roots, yieldRoots=yieldRoots, yieldTo=yieldTo, exclude=exclude,
                     bones='none', bone='none', fit='none', fitTo='none', fitScale=1.0, offset=[0, 0, 0], keepBase=False, enabled=True, order=len(rows) * 10, note=note or 'none'))
def d2(id, slot, name, model, bones, bone, fit, fitTo='slot', fitScale=1.0, offset=(0, 0, 0), keepBase=False, note='none'):
    rows.append(dict(id=id, slot=slot, name=name, source='dow2', model=model, roots='none', yieldRoots='none', yieldTo='none', exclude='none',
                     bones=bones, bone=bone, fit=fit, fitTo=fitTo, fitScale=fitScale, offset=list(offset), keepBase=keepBase, enabled=True, order=len(rows) * 10, note=note or 'none'))
C = lambda c: 'cc_sm_constructor_' + c
W = 'art/race_marine/troops_wargear/'
# ---- helmet / head (Titus wears no helmet by default)
sm2('TITUS_HELMET', 'helmet', "Titus's own helmet (SM2)", 'cc_titus', 'helmet_01', note='his Mk X helmet from the cinematic model; it keeps its Ultramarines paint (no SM2 colour mask)')
sm2('TAC_HELMET', 'helmet', 'Tactical Mk X helmet (SM2)', C('soldier'), 'soldier_helmet_01_grp,soldier_lenses_01_grp')
sm2('SGT_CREST_HELMET', 'helmet', "Sergeant's crested helmet (SM2)", C('soldier'), 'soldier_helmet_02_grp,soldier_lenses_02_grp')
sm2('FAN_CREST_HELMET', 'helmet', 'Transverse-crest veteran helmet (SM2)', C('soldier'), 'soldier_helmet_03_grp,soldier_lenses_03_grp')
sm2('MK8_HELMET', 'helmet', 'Mk VIII Errant helmet (SM2)', C('soldier'), 'helmet_mark8_grp')
sm2('LT_HELMET', 'helmet', "Lieutenant's helmet (SM2)", C('soldier'), 'helmet_lieutenant_grp')
sm2('ASSAULT_HELMET', 'helmet', 'Assault helmet (SM2)', C('raider'), 'raider_helmet_01_grp')
sm2('BULWARK_HELMET', 'helmet', 'Bulwark helmet (SM2)', C('tank'), 'tank_helmet_01_grp')
sm2('BULWARK_FLARED_HELMET', 'helmet', 'Bulwark flared helmet (SM2)', C('tank'), 'tank_helmet_03_grp')
sm2('HEAVY_HELMET', 'helmet', 'Heavy skull-faced helmet (SM2)', C('support'), 'support_helmet_01_grp')
sm2('VANGUARD_HELMET', 'helmet', 'Vanguard helmet (SM2)', C('berserk'), 'berserk_helmet_01_grp')
sm2('TECH_HELMET', 'helmet', 'Techmarine helmet (SM2)', C('engineer'), 'engineer_helmet_01_grp')
sm2('HEAD_TACTICAL', 'helmet', 'Bare head: Tactical veteran (SM2)', C('soldier'), 'soldier_head_01_grp')
sm2('HEAD_ASSAULT', 'helmet', 'Bare head: scarred Assault marine (SM2)', C('raider'), 'raider_head_01_grp')
sm2('HEAD_SNIPER', 'helmet', 'Bare head with rebreather (SM2)', C('sniper'), 'sniper_head_02_grp')
sm2('HEAD_HEAVY', 'helmet', 'Bare head with augmetic plate (SM2)', C('support'), 'support_head_01_grp')
sm2('HEAD_TECH', 'helmet', 'Bare head: Techmarine bionic cranium (SM2)', C('engineer'), 'engineer_head_01_grp')
HB = 'bip01 head,bip01 neck,bip01 jaw'
d2('D2_FC_HEAD', 'helmet', 'Force Commander, bare head (DoW II)', W + 'heads/force_commander_nobackpack/force_commander_nobackpack.model', HB, 'HEAD', 'height')
d2('D2_SGT_HELMET', 'helmet', 'Sergeant helmet (DoW II)', W + 'heads/space_marine_sgt_nobackpack/space_marine_sgt_nobackpack.model', HB, 'HEAD', 'height', 'TITUS_HELMET')
d2('D2_ASSAULT_HELMET', 'helmet', 'Assault Marine helmet (DoW II)', W + 'heads/assault_marine_nobackpack/assault_marine_nobackpack.model', HB, 'HEAD', 'height', 'TITUS_HELMET')
d2('D2_GABRIEL', 'helmet', 'Gabriel Angelos, bare head (DoW II)', W + 'heads/gabriel_head_nobackpack/gabriel_head_nobackpack.model', HB, 'HEAD', 'height')
d2('D2_TARKUS', 'helmet', 'Sergeant Tarkus, bare head (DoW II)', W + 'heads/tarkus_nobackpack/tarkus_nobackpack.model', HB, 'HEAD', 'height')
d2('D2_THADDEUS', 'helmet', 'Sergeant Thaddeus, bare head (DoW II)', W + 'heads/thaddeus_nobackpack/thaddeus_nobackpack.model', HB, 'HEAD', 'height')
d2('D2_AVITUS', 'helmet', 'Sergeant Avitus helmet (DoW II)', W + 'heads/avitus_nobackpack/avitus_head.model', HB, 'HEAD', 'height', 'TITUS_HELMET')
d2('D2_LIBRARIAN', 'helmet', 'Librarian, bare head (DoW II: Chaos Rising)', W + 'heads/librarian/librarian_head.model', HB, 'HEAD', 'height')
# ---- torso (each torso carries its own upper-arm plates, which step aside when the arms are swapped too)
def torso(id, name, c):
    core = f'{c}_torso_base,torso_chest,torso_chest1,torso_chest2,torso_chest3,torso_chest4,torso_chest5,torso_l_pauldron,torso_r_pauldron,torso_l_gauntlet,torso_r_gauntlet'
    sm2(id, 'torso', name, C(c), f'{core},{c}_cuirasse_01_grp,{c}_neck_01_grp,{c}_arm_L_01_grp,{c}_arm_R_01_grp', f'{c}_arm_L_01_grp,{c}_arm_R_01_grp', 'arms')
torso('TAC_TORSO', 'Tactical cuirass (SM2)', 'soldier')
torso('ASSAULT_TORSO', 'Assault cuirass (SM2)', 'raider')
torso('BULWARK_TORSO', 'Bulwark cuirass (SM2)', 'tank')
torso('SNIPER_TORSO', 'Sniper cuirass (SM2)', 'sniper')
torso('HEAVY_TORSO', 'Heavy cuirass (SM2)', 'support')
torso('TECH_TORSO', 'Techmarine cuirass (SM2)', 'engineer')
# ---- pauldrons
for side, L in (('pauldronL', 'L'), ('pauldronR', 'R')):
    w = 'Left' if L == 'L' else 'Right'
    picks = [('soldier', 2, 'Tactical pauldron, studded'), ('soldier', 3, 'Tactical pauldron, heavy rim'),
             ('raider', 2 if L == 'L' else 3, 'Assault pauldron, raised rim'), ('raider', 5, 'Assault pauldron, ornate'),
             ('tank', 4 if L == 'L' else 2, 'Bulwark pauldron'), ('support', 2 if L == 'L' else 3, 'Heavy pauldron, ornate'),
             ('engineer', 4, 'Techmarine pauldron')]
    if L == 'R': picks.insert(2, ('soldier', 5, 'Tactical pauldron, sculpted'))
    for c, i, nm in picks:
        sm2(f'{c.upper()}_PAD{L}{i}', side, f'{nm} (SM2)', C(c), f'{c}_shoulder_{L}_0{i}_grp')
    pad = f'bip01 {L.lower()} shoulderpad'; bone = f'shoulder_skinned_{L}'
    for a, nm in (('common', 'Power armour pauldron'), ('rare', 'Veteran pauldron'), ('epic', 'Master-crafted pauldron'), ('commander', "Force Commander's pauldron"), ('gabriel', "Gabriel Angelos's pauldron")):
        d2(f'D2_{a.upper()}_PAD{L}', side, f'{nm} (DoW II)', W + f'armour/power_armour_{a}/power_armour_{a}.model', pad, bone, 'pad', fitScale=1.1, note='turned about his front axis to his shoulder angle (DoW II rests its arms lower), then fitted to his pauldron')
# ---- arms / gauntlets
for c, nm in (('soldier', 'Tactical'), ('raider', 'Assault'), ('tank', 'Bulwark'), ('support', 'Heavy')):
    sm2(f'{c.upper()}_ARMS', 'arms', f'{nm} vambraces and gauntlets (SM2)', C(c), f'{c}_arm_L_01_grp,{c}_arm_R_01_grp,{c}_hand_L_01_grp,{c}_hand_R_01_grp')
# ---- backpack
sm2('TAC_BACKPACK', 'backpack', 'Tactical backpack (SM2)', C('soldier'), 'soldier_backpack_grp,soldier_backpack_cap_01_grp')
sm2('ASSAULT_JUMPPACK', 'backpack', 'Assault jump pack (SM2)', C('raider'), 'raider_jetpack_grp')
sm2('BULWARK_BACKPACK', 'backpack', 'Bulwark backpack (SM2)', C('tank'), 'tank_backpack_grp,tank_backpack_cap_01_grp')
sm2('VANGUARD_BACKPACK', 'backpack', 'Vanguard backpack, twin vents (SM2)', C('berserk'), 'berserk_backpack_01_grp,berserk_backpack_cap_01_grp')
sm2('SNIPER_BACKPACK', 'backpack', 'Sniper backpack (SM2)', C('sniper'), 'sniper_backpack_grp,sniper_backpack_cap_01_grp')
sm2('TECH_BACKPACK', 'backpack', 'Techmarine backpack with servo mount (SM2)', C('engineer'), 'engineer_backpack_01_grp')
d2('D2_BACKPACK', 'backpack', 'Space Marine backpack (DoW II)', W + 'accessories/space_marine_backpack/space_marine_backpack.model', 'bip01 spine3', 'powerplant_backpack', 'back')
d2('D2_GABRIEL_BACKPACK', 'backpack', "Gabriel Angelos's backpack (DoW II)", W + 'heads/gabriel/gabriel_head.model', 'bip01 spine3', 'powerplant_backpack', 'back', note='only the backpack of his head model (its spine-bound part) is taken')
d2('D2_FC_JUMPPACK', 'backpack', "Force Commander's jump pack (DoW II)", W + 'accessories/force_commander_jumppack/force_commander_jumppack.model', 'bip01 spine3', 'powerplant_backpack', 'back', fitScale=1.3, note='LEFT OUT: its thrusters and straps come apart and float about a metre behind him once fitted (offline check); SM2 Assault jump pack instead')
rows[-1]['enabled'] = False
d2('D2_IRON_HALO', 'backpack', "Titus's backpack + Iron Halo (DoW II)", W + 'accessories/iron_halo/iron_halo.model', 'bip01 spine3', 'powerplant_backpack', 'follow', 'D2_BACKPACK', keepBase=True, note='placed over his backpack as it sits over the DoW II backpack')
d2('D2_HALO_HADRIAN', 'backpack', "Titus's backpack + Laurels of Hadrian halo (DoW II)", W + 'accessories/iron_halo_laurels_of_hadrian/iron_halo_laurels_of_hadrian.model', 'bip01 spine3', 'powerplant_backpack', 'follow', 'D2_BACKPACK', keepBase=True, note='placed over his backpack as it sits over the DoW II backpack')
d2('D2_HALO_SKULL', 'backpack', "Titus's backpack + winged-skull halo (DoW II)", W + 'accessories/iron_halo_winged_skull/iron_halo_winged_skull.model', 'bip01 spine3', 'powerplant_backpack', 'follow', 'D2_BACKPACK', keepBase=True, note='placed over his backpack as it sits over the DoW II backpack')
# ---- legs / greaves
for c, nm in (('soldier', 'Tactical'), ('raider', 'Assault'), ('tank', 'Bulwark')):
    sm2(f'{c.upper()}_LEGS', 'legs', f'{nm} greaves (SM2)', C(c),
        f'{c}_knee_L_01_grp,{c}_knee_R_01_grp,{c}_shin_L_01_grp,{c}_shin_R_01_grp,{c}_boot_L_01_grp,{c}_boot_R_01_grp,torso_r_greave,torso_l_greaver,torso_l_greave,{c}_belt_base_grp,{c}_side_plate_L_01_grp,{c}_side_plate_R_01_grp',
        note='a slimmer waist than his own greaves: about 1% of the old surface has nothing within 12 cm (offline bind-pose check)')
# ---- belt / tabard
rows.append(dict(id='NO_TABARD', slot='tabard', name='No tabard (bare belt)', source='none', model='none', roots='none', yieldRoots='none', yieldTo='none', exclude='none',
                 bones='none', bone='none', fit='none', fitTo='none', fitScale=1.0, offset=[0, 0, 0], keepBase=False, enabled=True, order=len(rows) * 10, note='hides his tabard; his belt is part of his greaves'))
sm2('LONG_TABARD', 'tabard', 'Long front tabard (SM2)', C('soldier'), 'soldier_tabard_02_grp')
sm2('FULL_TABARD', 'tabard', 'Front-and-back tabard (SM2)', C('soldier'), 'soldier_tabard_04_grp')
sm2('SIDE_DRAPE', 'tabard', 'Side drape (SM2)', C('soldier'), 'soldier_tabard_03_grp')
sm2('HONOUR_CHAINS', 'tabard', 'Honour chains (SM2)', C('soldier'), 'soldier_tabard_01_grp')
sm2('BATTLE_SKIRT', 'tabard', 'Bulwark battle skirt (SM2)', C('tank'), 'tank_tabard_01_grp')
sm2('TECH_ROBE', 'tabard', 'Techmarine robe skirt (SM2)', C('engineer'), 'engineer_tabard_02_grp')
A = {'about': "Titus's armour pieces for the Customize Titus menu, one row per option (each slot's first choice is always his own piece). source sm2: built from an SM2 armour-customisation model (roots = its object groups, bound bone-for-bone to his skeleton); yieldRoots hide when the yieldTo slot is customised too. source dow2: a rigid piece cut from a DoW II wargear model (the triangles whose strongest bone is in bones), fitted (fit: height|box|back|bone|pad|follow, against fitTo: slot = his own piece, or an option id) and bound to his SM2 bone. keepBase: worn on top of his own piece. Every row passed the offline fit check (research notes in the README).",
     'columns': list(rows[0].keys()), 'rows': rows}
json.dump(S, open(os.path.join(ROOT, 'titusSlots.json'), 'w'), indent=1, ensure_ascii=False)
json.dump(A, open(os.path.join(ROOT, 'titusArmour.json'), 'w'), indent=1, ensure_ascii=False)
sv = json.load(open(os.path.join(ROOT, 'survivor.json')))
for k, v in (('paintPrimary', [24, 54, 128]), ('paintSecondary', [178, 140, 64]), ('paintDecal', 'd_shldr_ultramarines_01'), ('paintDecalTint', [232, 232, 236])):
    if k not in sv['columns']: sv['columns'].append(k)
    sv['rows'][0][k] = v
json.dump(sv, open(os.path.join(ROOT, 'survivor.json'), 'w'), indent=1, ensure_ascii=False)
from collections import Counter
print(Counter((r['slot'], r['source']) for r in rows))
