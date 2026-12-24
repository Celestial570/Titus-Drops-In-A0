import json
C = {}
def add(model, oid, slot, roots): C.setdefault('cc_sm_constructor_' + model, {})[oid] = (slot, roots, '')
for cls in ['soldier', 'tank', 'raider', 'berserk', 'sniper', 'support', 'engineer']:
    g = lambda s: f'{cls}_{s}_grp'
    torso_core = [f'{cls}_torso_base', 'torso_chest', 'torso_chest1', 'torso_chest2', 'torso_chest3', 'torso_chest4', 'torso_chest5', 'torso_l_pauldron', 'torso_r_pauldron', 'torso_l_gauntlet', 'torso_r_gauntlet']
    add(cls, f'{cls}_torso_c1', 'torso', torso_core + [g('cuirasse_01'), g('neck_01')])
    add(cls, f'{cls}_torso_full', 'torso', [g('torso_base'), g('cuirasse_01'), g('neck_01')])
    add(cls, f'{cls}_cuirasse_only1', 'torso', [g('cuirasse_01')])
    add(cls, f'{cls}_arms1', 'arms', [g('arm_L_01'), g('arm_R_01'), g('hand_L_01'), g('hand_R_01')])
    add(cls, f'{cls}_hands1', 'arms', [g('hand_L_01'), g('hand_R_01')])
    add(cls, f'{cls}_legs1', 'legs', [g('knee_L_01'), g('knee_R_01'), g('shin_L_01'), g('shin_R_01'), g('boot_L_01'), g('boot_R_01'), 'torso_r_greave', 'torso_l_greaver', 'torso_l_greave', g('belt_base')])
    for i in range(1, 7):
        add(cls, f'{cls}_padL{i}', 'pauldronL', [g(f'shoulder_L_0{i}')])
        add(cls, f'{cls}_padR{i}', 'pauldronR', [g(f'shoulder_R_0{i}')])
    for i in range(1, 8):
        add(cls, f'{cls}_helm{i}', 'helmet', [g(f'helmet_0{i}'), g(f'lenses_0{i}')])
    for i in range(1, 3):
        add(cls, f'{cls}_head{i}', 'helmet', [g(f'head_0{i}')])
    for b in ['backpack', 'backpack_01', 'jetpack', 'backpack_02', 'backpack_03']:
        add(cls, f'{cls}_{b}', 'backpack', [g(b)])
    for i in range(1, 7):
        add(cls, f'{cls}_tabard{i}', 'tabard', [g(f'tabard_0{i}')])
add('soldier', 'mark8', 'helmet', ['helmet_mark8_grp'])
add('soldier', 'lieutenant', 'helmet', ['helmet_lieutenant_grp'])
json.dump(C, open('cands.json', 'w'), indent=0)
print({k: len(v) for k, v in C.items()})
