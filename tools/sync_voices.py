"""Conversation Mode race voice barks: src/Voices/<RaceFolder>/<file> -> bundled CMVoice_<Race>_<Gender>_<Tag>.wav.
Usage: sync_voices.py <Voices folder> <ConversationMode mod folder>   (needs ffmpeg)
Race folder names: Altmer, Argonians, Bosmer, Bretons, Dunmer, Imperials, Khajiit, Nord(s), Orc(s), Redguard(s).
File names: Fem... / Female... = women, Male... = men, anything else = both. The rest of the name is a free tag
(FemO, Fem2, MaleHmm); a single vowel tag (A E I O U) marks a vowel bark used for words with that vowel.
Formats: .mp3 .wav .ogg .flac .m4a. The manifest's CMVoice_ entries are rewritten to match."""
import json, re, subprocess, sys
from pathlib import Path
RACES = {"altmer": "Altmer", "highelf": "Altmer", "argonian": "Argonian", "bosmer": "Bosmer", "woodelf": "Bosmer",
         "breton": "Breton", "dunmer": "Dunmer", "darkelf": "Dunmer", "imperial": "Imperial", "khajiit": "Khajiit",
         "nord": "Nord", "orc": "Orc", "orsimer": "Orc", "redguard": "Redguard"}
src, mod = Path(sys.argv[1]), Path(sys.argv[2])
out = mod / "Voices"; out.mkdir(exist_ok=True)
for old in out.glob("CMVoice_*.wav"): old.unlink()
made = []
for d in sorted(p for p in src.iterdir() if p.is_dir()):
    k = re.sub(r"[^a-z]", "", d.name.lower())
    race = RACES.get(k) or RACES.get(k.rstrip("s"))
    if not race: print("skip folder", d.name); continue
    for f in sorted(d.iterdir()):
        if f.suffix.lower() not in (".mp3", ".wav", ".ogg", ".flac", ".m4a"): continue
        stem = re.sub(r"[^A-Za-z0-9]", "", f.stem)
        m = re.match(r"(?i)^(female|fem|f(?=[A-Z0-9_]|$)|male|m(?=[A-Z0-9_]|$))(.*)$", stem)
        g = "Any"; tag = stem
        if m: g = "Female" if m.group(1).lower().startswith("f") else "Male"; tag = m.group(2)
        tag = tag or "1"
        name = "CMVoice_%s_%s_%s" % (race, g, tag); n = 2
        while (out / (name + ".wav")).exists(): name = "CMVoice_%s_%s_%s%d" % (race, g, tag, n); n += 1
        subprocess.run(["ffmpeg", "-v", "error", "-y", "-i", str(f), "-af", "silenceremove=start_periods=1:start_threshold=-45dB,areverse,silenceremove=start_periods=1:start_threshold=-45dB,areverse", "-ac", "1", "-ar", "22050", "-sample_fmt", "s16", str(out / (name + ".wav"))], check=True)
        made.append(name); print(f.relative_to(src), "->", name)
man = mod / "ConversationMode.dfmod.json"; j = json.loads(man.read_text(encoding="utf-8"))
j["Files"] = [x for x in j["Files"] if "/CMVoice_" not in x] + ["Assets/Game/Mods/ConversationMode/Voices/%s.wav" % n for n in made]
man.write_text(json.dumps(j, indent=4), encoding="utf-8")
print(len(made), "voice bark(s) bundled")
