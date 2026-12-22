from pathlib import Path
from struct import pack, pack_into
from tempfile import TemporaryDirectory
import unittest
from zipfile import ZipFile
import zlib

if __package__:
    from . import vc_hashes as vc
else:
    import vc_hashes as vc


def assembly(payload, magic=0x10b):
    data = bytearray(1024)
    data[:2] = b"MZ"
    pe = 128
    pack_into("<I", data, 60, pe)
    data[pe:pe+4] = b"PE\x00\x00"
    pack_into("<H", data, pe + 6, 1)
    pack_into("<H", data, pe + 20, 240)
    pack_into("<H", data, pe + 24, magic)
    pack_into("<II", data, pe + 24 + (96 if magic == 0x10b else 112) + 48, 8192, 56)
    pack_into("<III", data, pe + 24 + 240 + 12, 8192, 512, 512)
    content = b"MPDB" + pack("<I", len(payload)) + zlib.compress(payload)[2:-4]
    pack_into("<IIII", data, 512 + 28 + 12, 17, len(content), 0, 672)
    data[672:672+len(content)] = content
    return bytes(data)


class Digest(unittest.TestCase):
    def test_pdb(self):
        for magic in (0x10b, 0x20b):
            payload = b"BSJB" + bytes(range(255))
            self.assertEqual(vc.pdb(assembly(payload, magic)), payload)
        with self.assertRaises(ValueError):
            vc.pdb(assembly(b"unexpected"))

    def build(self, folder, system, text):
        folder.mkdir()
        commit = "f" * 64
        spec = (f'<package><metadata><id>{vc.PACKAGE}</id>\n<version>1.2.0</version>'
                f'<repository commit="{commit}" url="https://github.com/Immutive/Immutive"/>'
                '</metadata></package>')
        with ZipFile(folder / (vc.PACKAGE + ".1.2.0.nupkg"), "w") as z:
            z.writestr(vc.SPEC, spec.replace("\n", "\r\n") if system == "windows" else spec)
            for name in vc.DLLS:
                z.writestr(name, assembly(b"BSJB" + text))
        return vc.collect(folder, system, commit)

    def test_independent_content(self):
        with TemporaryDirectory() as root:
            where = Path(root)
            linux = self.build(where / "linux", "linux", b"first")
            same = self.build(where / "same", "windows", b"first")
            changed = self.build(where / "changed", "windows", b"second")
            self.assertEqual(vc.compare(linux, same)["different"], ["manifest", "package"])
            self.assertFalse(vc.compare(linux, changed)["equal"][vc.DLLS[0] + ".pdb"])
            for bad in [dict(platform="linux"), dict(hashes={}), dict(commit="1"*64), dict(version="1.3.0")]:
                with self.assertRaises(ValueError):
                    vc.compare(linux, changed | bad)

    def test_single_candidate(self):
        import json
        with TemporaryDirectory() as root:
            feed = Path(root) / "source"
            linux = self.build(feed, "linux", b"content")
            (feed / "vc-hashes-linux.json").write_text(json.dumps(linux))
            source = vc.verify_input(feed, linux["commit"], linux["version"])
            self.assertFalse(vc.compare(linux, vc.collect(feed, "windows", linux["commit"]))["different"])
            with self.assertRaisesRegex(ValueError, "Stale"):
                vc.verify_input(feed, "0"*64, linux["version"])
            source.write_bytes(source.read_bytes() + b"extra")
            with self.assertRaisesRegex(ValueError, "differs"):
                vc.verify_input(feed, linux["commit"], linux["version"])
