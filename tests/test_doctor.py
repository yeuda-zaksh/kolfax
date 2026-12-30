"""פתרון תקלות: אילו תקלות נמצאות, מה מתקנים, ומה נשאר להסביר. בלי לגעת במחשב."""
import os, sys
sys.path.insert(0, os.path.join(os.path.dirname(os.path.abspath(__file__)), "..", "app"))
import doctor

ok = dict(old_windows=False, call_bug="", developer=True, package=True, privacy="Allow", mic="Allow", radio="On",
          adapters=[{"name": "BT", "id": "USB\\X", "problem": 0}], phonelink=False, speakers=1, microphones=1,
          services={n: {"status": "Running", "start": "Automatic"} for n in doctor.SERVICES})
phone = dict(connected=True, mode="windows", devices=1)
keys = lambda facts=ok, state=phone: [p["key"] for p in doctor.examine(facts, state)]
assert keys() == [] and keys({}) == [] and doctor.phone_problem(phone) is None
assert keys({**ok, "old_windows": True, "radio": "Off"}) == ["old_windows"]
assert keys({**ok, "radio": "Off"}) == ["radio"] and keys({**ok, "radio": "None", "adapters": []}) == ["no_adapter"]
assert keys({**ok, "developer": False, "package": False}) == ["developer"] and keys({**ok, "package": False}) == ["package"]
assert keys({**ok, "privacy": "Deny", "mic": "Deny", "microphones": 0}) == ["privacy", "mic", "microphones"]
assert keys({**ok, "phonelink": True}) == [] and keys({**ok, "phonelink": True}, {"connected": False}) == ["phonelink"]

# שירות שמופעל לפי צורך ועומד אינו תקלה; מושבת כן
services = {**ok["services"], "PhoneSvc": {"status": "Stopped", "start": "Manual"}}
assert keys({**ok, "services": services}) == []
services = {**services, "PhoneSvc": {"status": "Stopped", "start": "Disabled"}, "Audiosrv": {"status": "Stopped", "start": "Automatic"}}
found = doctor.examine({**ok, "services": services, "adapters": [{"name": "BT", "id": "USB\\A'B", "problem": 22}]}, phone)
assert [p["key"] for p in found] == ["service:Audiosrv", "service:PhoneSvc", "adapter"]
script = doctor.admin_script(found)
assert "Start-Service 'Audiosrv'" in script and "config PhoneSvc start= demand" in script and "'USB\\A''B'" in script and '"' not in script
assert doctor.admin_script(doctor.examine(ok, phone)) == ""
dev = doctor.admin_script(doctor.examine({**ok, "developer": False}, phone))
assert "AllowDevelopmentWithoutDevLicense" in dev and '"' not in dev

assert doctor.phone_problem({"connected": False, "devices": 0})["key"] == "no_phone"
assert doctor.phone_problem({"connected": False, "devices": 1})["key"] == "no_connect"
assert doctor.phone_problem({"connected": True, "mode": "at"})["key"] == "dial_only"

# בזמן שיחה רק בודקים
doctor.probe = lambda: {**ok, "radio": "Off"}
touched = []
doctor.user_fixes = lambda problems: touched.append(1)
doctor.run_as_admin = lambda *a: touched.append(2)
fixed, left = doctor.repair({**phone, "in_call": True})
assert fixed == [] and [p["key"] for p in left] == ["radio"] and not touched
states = iter([{**ok, "radio": "Off"}, ok])
doctor.probe = lambda: next(states)
fixed, left = doctor.repair(phone)
assert [p["key"] for p in fixed] == ["radio"] and left == [] and touched
# מצב מפתח מופעל רק אחרי אישור
scripts = []
doctor.run_as_admin = lambda script, *a: scripts.append(script) or True
doctor.setup_bridge.developer_mode = lambda: False
doctor.probe = lambda: {**ok, "developer": False}
doctor.repair(phone)
assert not scripts
doctor.repair({**phone, "allow_developer": True})
assert "AppModelUnlock" in scripts[0]
assert "תוקן" in doctor.report(fixed, left) and "1." in doctor.report([], found)
print("doctor OK")
