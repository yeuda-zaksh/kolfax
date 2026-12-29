"""כמו shot.py, במראה הבהיר ורק המסכים העיקריים."""
import json, os
H = os.path.dirname(os.path.abspath(__file__))
src = open(os.path.join(H, "shot.py"), encoding="utf-8").read().split("app._bug = ")[0].replace("app = main.BTPhoneApp();", 'json.dump({"theme": "light"}, open(main.SETTINGS_PATH, "w")); app = main.BTPhoneApp();').replace("shot(app, \"", "shot(app, \"light_")
exec(compile(src.replace('shot(app, name + ".png")', 'shot(app, "light_" + name + ".png")') + '\napp._open_options(); run(.6); shot(app, "light_options.png"); app.on_close()', os.path.join(H, "shot.py"), "exec"))
