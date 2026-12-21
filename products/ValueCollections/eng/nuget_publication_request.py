"""Parse an explicit NuGet promotion request; never infer a publish operation."""
import json
import os
from pathlib import Path
import re
import subprocess

from publish_nuget import validate_stable_tag
from release import REPOSITORY, require

REQUEST = Path(".github/nuget-publication-request.json")


def validate(data):
    require(type(data) is dict and set(data) == {"schema", "tag", "dry_run", "nuget_user"},
            "Invalid NuGet promotion request keys.")
    require(type(data["schema"]) is int and data["schema"] == 1, "Unsupported request schema.")
    require(type(data["tag"]) is str and type(data["dry_run"]) is bool, "Tag and dry-run must be explicit.")
    validate_stable_tag(data["tag"])
    username = data["nuget_user"]
    require(type(username) is str and (username == "" or re.fullmatch(r"[A-Za-z0-9_.-]{1,128}", username) is not None),
            "Use a NuGet.org username, not an email or credential.")
    require(data["dry_run"] or bool(username), "Real publication requires a NuGet.org username.")
    return data


def select(environment, read_request):
    require(environment["GITHUB_REPOSITORY"] == REPOSITORY
            and environment["GITHUB_REF"] == "refs/heads/main", "NuGet promotion only runs on main.")
    event = environment["GITHUB_EVENT_NAME"]
    if event == "push":
        return validate(read_request())
    require(event == "workflow_dispatch", "Unexpected promotion event.")
    flag = environment["INPUT_DRY_RUN"]
    require(flag in ("true", "false"), "Explicit dry-run boolean required.")
    return validate({"schema": 1, "tag": environment["INPUT_TAG"],
                     "dry_run": flag == "true", "nuget_user": environment["INPUT_NUGET_USER"]})


def read_committed_request():
    head = subprocess.check_output(["git", "rev-parse", "HEAD"], text=True).strip()
    require(head == os.environ["GITHUB_SHA"], "Checkout differs from the reviewed main commit.")
    data = subprocess.check_output(["git", "show", f"HEAD:{REQUEST.as_posix()}"], text=True)
    return json.loads(data)


if __name__ == "__main__":
    selected = select(os.environ, read_committed_request)
    with Path(os.environ["GITHUB_OUTPUT"]).open("a", encoding="utf-8") as output:
        output.write(f"tag={selected['tag']}\ndry_run={str(selected['dry_run']).lower()}\nnuget_user={selected['nuget_user']}\n")
