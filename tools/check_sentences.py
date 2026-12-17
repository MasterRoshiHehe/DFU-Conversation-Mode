#!/usr/bin/env python3
"""Conversation Mode sentence check (v0.43.3). THE SENTENCE RULE (user 2026-12-17): every player path reads as ONE
sentence: the header is the sentence so far, each row only continues it. Mirrors ContextualResponses.JoinSentence /
LeadValid / Valid. Usage: check.py <InWorld src folder> [report.md]
Reports every lead and continuation that breaks the rule, per section, and prints sample joined sentences."""
import os, re, sys, random, collections
src = sys.argv[1]; out = sys.argv[2] if len(sys.argv) > 2 else None
OPENERS = ["sorry", "forgive", "pardon", "apologies", "my apologies", "i apologise", "i apologize", "i'm sorry", "i am sorry",
           "look,", "fine,", "fine.", "listen", "please,", "well,", "ah,", "oh,", "alright", "all right", "okay", "ok,", "hey", "so,", "yes", "no,"]
def rowtext(f):
    f = f.strip()
    if f.startswith("..."): f = f[3:].lstrip()
    return f
def two_sentences(body):
    return any(body[i] in ".!?" and body[i+1] == " " for i in range(len(body)-1))
NAMES = ["Dibella", "Mara", "Akatosh", "Arkay", "Julianos", "Kynareth", "Stendarr", "Zenithar", "Tamriel", "Valenwood", "Hammerfell",
         "Skyrim", "Morrowind", "Elsweyr", "Black Marsh", "High Rock", "Daggerfall", "Wayrest", "Sentinel", "Red Lantern", "Lantern",
         "Iliac Bay", "Bay", "Dark Brotherhood", "Thieves Guild", "Mages Guild", "Fighters Guild", "Daedra", "Mundus", "Sheogorath", "Molag", "Mehrunes"]
def capital_ok(f):
    if not f[0].isupper(): return True
    if f == "I" or f.startswith(("I ", "I'", "I\u2019", "I,")): return True
    return any(f.startswith(n) for n in NAMES)
def valid(frag, apology=False, capital=False):
    f = rowtext(frag).lstrip(",").strip()
    if not f: return "empty"
    if not capital and f[0] != "%" and not capital_ok(f): return "starts with a capital (a new sentence)"
    low = f.lower()
    for o in OPENERS:
        if low.startswith(o): return "restarts with '%s'" % o
    if apology and any(w in low for w in ("sorry", "apolog", "forgive me", "pardon")): return "apologises again"
    body = f[:-3] if f.endswith("...") else f
    body = body.rstrip(".!?\"' ")
    if two_sentences(body): return "two sentences"
    return None
def lead_valid(lead):
    f = lead.strip()
    if not (f.endswith("...") or f.endswith("?")): return "does not trail off with '...' (or end as a question)"
    if two_sentences(f.rstrip(".?, ")): return "two sentences"
    return None
def join(frags):
    acc = None
    for f in frags:
        f = f.strip()
        if f.startswith("..."): f = f[3:].lstrip()
        if not f: continue
        if acc is None: acc = f; continue
        prev = acc.rstrip()
        if prev.endswith("..."): prev = prev[:-3].rstrip()
        acc = prev + " " + f
    return acc or ""
S = collections.OrderedDict(); cur = None
def load(fn):
    global cur
    p = os.path.join(src, fn)
    if not os.path.exists(p): return
    for l in open(p, encoding="utf-8"):
        l = l.strip()
        if not l or l.startswith("#"): continue
        if l.startswith("[") and l.endswith("]"): cur = S.setdefault(l[1:-1], []); continue
        if cur is not None: cur.append(l)
for fn in ("ContextLines.txt", "ArchContextLines.txt", "ContextPathLines.txt", "ServiceLines.txt"): load(fn)   # v0.44.0 + services
# excuses
EX = collections.OrderedDict(); ex = None
p = os.path.join(src, "ApologyReasons.txt")
for l in open(p, encoding="utf-8"):
    l = l.strip()
    if not l or l.startswith("#"): continue
    m = re.match(r"\[Excuse:(.+)\]$", l)
    if m: ex = EX.setdefault(m.group(1), {"Polite": [], "Normal": [], "Blunt": []}); continue
    m = re.match(r"(Polite|Normal|Blunt)\s*=\s*(.*)$", l)
    if m and ex is not None: ex[m.group(1)].append(m.group(2))
LEADS = re.compile(r"^(Path:Apology:(Lead|Again)|Path:Apology:Silence|Path:Bribe:(Lead|Ask)|Path:Intimidate:(Lead|Refund:Lead)|Path:Smooth:Lead|Service:Lead:)")
CONTS = re.compile(r"^(Path:Bribe:(Amount|Haggle)|Path:Intimidate:Means|Path:Smooth:Way|Apology:Plain|Service:(?!Lead:|Reply|Refuse|NoGold|Room:(Done|Free|TooLong))\w+:(Polite|Normal|Blunt)$)")
SVC = re.compile(r"^Service:(\w+):(Polite|Normal|Blunt)$")
APOL = re.compile(r"^(Apology:Plain|Path:Apology:Silence)")
bad = collections.defaultdict(list); total = collections.Counter()
for k, lines in S.items():
    if LEADS.match(k) and not k.startswith("Path:Apology:Silence") and not k.startswith("Path:Bribe:Ask"):
        for l in lines:
            total["leads"] += 1
            why = lead_valid(l)
            if why: bad[k].append((why, l))
    elif CONTS.match(k) or k.startswith("Path:Apology:Silence") or k.startswith("Path:Bribe:Ask"):
        for l in lines:
            total["parts"] += 1
            why = valid(l, bool(APOL.match(k)), k.startswith(("Path:Bribe:Ask", "Path:Bribe:Haggle")))
            if not why and (k.startswith("Path:Apology:Silence") or k.startswith("Path:Bribe:Ask")) and not l.strip().endswith("..."):
                why = "a middle step must trail off with '...'"
            m = SVC.match(k)
            if not why and m:   # v0.44.0: Polite/Normal leads are questions, Blunt statements; Room steps trail off
                e = l.rstrip()
                if m.group(1) in ("Room", "RoomMore"):
                    if not e.endswith("..."): why = "a middle step must trail off with '...'"
                elif m.group(2) == "Blunt" and not e.endswith("."): why = "Blunt service rows end '.'"
                elif m.group(2) != "Blunt" and not e.endswith("?"): why = "Polite/Normal service rows end '?'"
            if why: bad[k].append((why, l))
for xid, tones in EX.items():
    for t, lines in tones.items():
        for l in lines:
            total["excuses"] += 1
            why = valid(l, True)
            if why: bad["Excuse:%s (%s)" % (xid, t)].append((why, l))
n = sum(len(v) for v in bad.values())
R = ["# Sentence check (CM v0.44.0)", "", "Rule: every player path reads as ONE sentence (header = sentence so far, rows only continue it).",
     "", "Checked: %d leads, %d continuations, %d excuse lines. **%d break the rule** in %d sections." % (total["leads"], total["parts"], total["excuses"], n, len(bad)), ""]
for k, v in bad.items():
    R.append("## [%s] %d" % (k, len(v)))
    for why, l in v[:6]: R.append("- %s: `%s`" % (why, l))
    if len(v) > 6: R.append("- ... %d more" % (len(v) - 6))
    R.append("")
# samples
random.seed(7)
def g(k): return [l for l in S.get(k, []) if not (lead_valid(l) if LEADS.match(k) and not k.startswith(("Path:Apology:Silence","Path:Bribe:Ask")) else valid(l, bool(APOL.match(k)), k.startswith(("Path:Bribe:Ask", "Path:Bribe:Haggle"))))]
R.append("## Sample sentences (valid lines only)")
fill = lambda s: s.replace("%address", "my lady").replace("%gold", "50 gold").replace("%deity", "Dibella")
for t in ("Polite", "Normal", "Blunt"):
    lead = g("Path:Apology:Lead:" + t); exs = [l for x in EX.values() for l in x[t] if not valid(l, True)]
    if lead and exs: R.append("- Apologize %s: %s" % (t, fill(join([random.choice(lead), random.choice(exs)]))))
    for P in ("Talk", "Look", "Fix"):
        a, b, c = g("Path:Bribe:Lead:%s:%s" % (P, t)), g("Path:Bribe:Ask:%s:%s" % (P, t)), g("Path:Bribe:Amount:%s:%s" % (P, t))
        if a and b and c: R.append("- Bribe %s %s: %s" % (P, t, fill(join([random.choice(a), random.choice(b), random.choice(c)]))))
    a = g("Path:Intimidate:Lead:" + t)
    for m in ("Strength", "Magic", "Shadow"):
        b = g("Path:Intimidate:Means:%s:%s" % (m, t))
        if a and b: R.append("- Intimidate %s %s: %s" % (m, t, fill(join([random.choice(a), random.choice(b)]))))
    for k in ("Lantern", "Charm", "Street"):
        a = g("Path:Smooth:Lead:%s:%s" % (k, t))
        for w in ("Compliment", "Jest"):
            b = g("Path:Smooth:Way:%s:%s:%s" % (k, w, t))
            if a and b: R.append("- Smooth %s/%s %s: %s" % (k, w, t, fill(join([random.choice(a), random.choice(b)]))))
    a = g("Service:Lead:" + t)
    for kk in ("Repair", "Training", "Room"):
        b = g("Service:%s:%s" % (kk, t))
        if a and b: R.append("- Service %s %s: %s" % (kk, t, fill(join([random.choice(a), random.choice(b)] + (["three nights at 45 gold" + ("." if t == "Blunt" else "?")] if kk == "Room" else [])))))
txt = "\n".join(R) + "\n"
if out: open(out, "w", encoding="utf-8").write(txt)
print("%d breaks in %d sections (%d leads, %d parts, %d excuses checked)" % (n, len(bad), total["leads"], total["parts"], total["excuses"]))
