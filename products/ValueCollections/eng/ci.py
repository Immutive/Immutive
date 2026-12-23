"""Execute the managed product suite."""
from pathlib import Path
import subprocess


def check():
    subprocess.run(["dotnet", "test", "tests/Immutive.ValueCollections.Tests", "-c", "Release",
                    "--logger", "trx"],
                   cwd=Path(__file__).resolve().parents[1], check=True)


if __name__ == "__main__":
    check()
