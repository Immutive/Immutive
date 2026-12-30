"""Read-only structural check. Does not check MSIX registration or activation."""
from pathlib import Path
import re
import sys
import xml.etree.ElementTree as ET

def check(path, *, original=False):
    root = ET.parse(path).getroot()
    ns = {"ext": "http://schemas.microsoft.com/appx/manifest/uap/windows10/3"}
    apps = [node for node in root.findall("./{*}Applications/{*}Application")
            if node.get("Id") == "App"]
    if len(apps) != 1:
        return False
    app = apps[0]
    details = app.find("./{*}VisualElements")
    records = app.findall("./{*}Extensions/ext:Extension[@Category='windows.appExtension']/"
                          "ext:AppExtension[@Name='com.microsoft.windows.copilotkeyprovider']", ns)
    if len(records) != 1 or details is None:
        return False
    row = records[0]
    # AppExtension.Id identifies the extension entry point. It has its own syntax.
    extension_id = row.get("Id", "")
    if original:
        entry_ok = extension_id == app.get("Id") and row.get("PublicFolder") == "Public"
    else:
        entry_ok = (
            re.fullmatch(r"[A-Za-z0-9-][A-Za-z0-9.-]{1,38}", extension_id) is not None
            and re.fullmatch(r'[^<>:"|?*]{1,256}', row.get("PublicFolder", "")) is not None
        )
    return entry_ok and all(
        row.get(key, "").startswith("ms-resource:") and row.get(key) == details.get(key)
        for key in ("DisplayName", "Description"))


if __name__ == "__main__":
    folder = Path(sys.argv[1]) / "src/modules/cmdpal/Microsoft.CmdPal.UI"
    ok = True
    for filename in ["Package.appxmanifest", "Package-Dev.appxmanifest"]:
        result = check(folder / filename, original="--original" in sys.argv[2:])
        print(filename, result)
        ok &= result
    sys.exit(0 if ok else 1)
