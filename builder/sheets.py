import json, os
ROOT = os.path.join(os.path.dirname(os.path.abspath(__file__)), '..')
NAMES = ['survivor', 'skills', 'enemies', 'sounds', 'hooks', 'artifacts', 'skins', 'droppod', 'bolter', 'tyranidActions', 'executions', 'legions', 'allies', 'beacon', 'shop', 'heroes', 'heroSkills', 'titusSlots', 'titusArmour', 'projectiles', 'effects', 'allyVoices']

def load():
    out = {}
    for n in NAMES:
        with open(os.path.join(ROOT, 'sheets', n + '.json'), encoding='utf-8') as f:
            out[n] = json.load(f)
    return out
