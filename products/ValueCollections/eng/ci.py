"""Execute the managed product suite with the same reports locally and on Actions."""
from pathlib import Path
import subprocess


def check():
    subprocess.run(["dotnet", "test", "tests/Immutive.ValueCollections.Tests", "-c", "Release",
                    "--logger", "trx", "--collect", "XPlat Code Coverage"],
                   cwd=Path(__file__).resolve().parents[1], check=True)


if __name__ == "__main__":
    check()
