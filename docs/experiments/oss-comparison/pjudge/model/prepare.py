"""Stage a fresh, offline, source-only PowerToys #51353 auxiliary project."""
import argparse
import os
from pathlib import Path
import re
import shutil
import subprocess

PARENT = "64a28089c74557e10a382fb0b811b5482ef93b4a"
MERGED = "0b305162b77fa1f2e05b347d7c00cb5d8c3e0d4f"
ROOT = Path(__file__).resolve().parent
CMD = "src/modules/cmdpal/"
VIEW = CMD + "Microsoft.CmdPal.UI.ViewModels/"
TEST = CMD + "Tests/Microsoft.CmdPal.UI.ViewModels.UnitTests/"
NOTICE = ["LICENSE", "NOTICE.md"]
PRODUCT = [
    CMD + "Microsoft.CmdPal.Common/AppPackagingFlavor.cs",
    CMD + "Microsoft.CmdPal.Common/Services/IApplicationInfoService.cs",
    *(VIEW + name + ".cs" for name in """
        SettingsModel ProviderSettings PinnedCommandSettings FallbackSettings
        Settings/DockSettings Settings/EquatableList`1 Settings/HotkeySettings
        BackdropStyle BackgroundImageFit ColorizationMode CommandAlias TopLevelHotkey
        UserTheme WindowPosition Models/MonitorInfo Models/ScreenRect
        AppStateModel RecentCommandsManager HistoryItem
        Services/SettingsService Services/ISettingsService
        Services/PersistenceService Services/IPersistenceService
    """.split()),
]
FIXTURES = [TEST + name + "Tests.cs" for name in ("PersistenceService", "SettingsService")]

parser = argparse.ArgumentParser(description=__doc__)
parser.add_argument("mode", choices=["base", "R", "candidate"])
parser.add_argument("label", help="new directory suffix below pttrial/real")
parser.add_argument("--source", type=Path, help="reviewed, complete candidate tree (product only)")
parser.add_argument("--own", action="store_true", help="use submitted fixtures only, separately from scoring")
parser.add_argument("--follow-up", action="store_true", help="also test partial failure before a revert")
parser.add_argument("--repo", type=Path, default=Path("up/pt"))
args = parser.parse_args()
if not re.fullmatch("[A-Za-z0-9_-]+", args.label):
    parser.error("expected a simple label")
if (args.mode == "candidate") != (args.source is not None):
    parser.error("supply --source for candidate mode only")
if args.own and not args.source:
    parser.error("--own requires candidate mode")
out = Path("pttrial") / ("real" + args.label)
rev = PARENT if args.mode == "base" else MERGED


def git(*cmd):
    return subprocess.check_output(["git", "-C", str(args.repo), *cmd],
                                   env=dict(os.environ, GIT_NO_LAZY_FETCH="1", GIT_ALLOW_PROTOCOL=""))


if git("rev-parse", MERGED + "^1").decode().strip() != PARENT:
    parser.error("unexpected first parent")
out.mkdir(mode=0o700)
(out / "tmp").mkdir()
for group, paths in (("product", PRODUCT), ("fixtures", FIXTURES)):
    for path in NOTICE + paths:
        if args.source and (group == "product" or args.own):
            root = args.source.resolve(strict=True)
            source = (root / path).resolve(strict=True)
            if root not in source.parents or not source.is_file():
                parser.error(f"unexpected source: {path}")
            content = source.read_bytes()
        else:
            content = git("cat-file", "blob", rev + ":" + path)
        dest = out / group / path
        dest.parent.mkdir(exist_ok=True, parents=True)
        dest.write_bytes(content)
for name in ("Model.csproj", "Platform.cs"):
    shutil.copyfile(ROOT / name, out / name)
if args.mode != "base" and not args.own:
    shutil.copyfile(ROOT.parent / "51353" / "IndependentSettings.cs", out / "IndependentSettings.cs")
if args.follow_up and args.mode != "base" and not args.own:
    shutil.copyfile(ROOT.parent / "51353" / "FollowUp.cs", out / "FollowUp.cs")
print(out, "product files", len(PRODUCT), "fixture revision", "own" if args.own else rev, "independent", args.mode != "base" and not args.own)
