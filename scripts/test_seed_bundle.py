"""Exercise delivered bytes, repeat preservation and bounded failure handling."""
import json
from pathlib import Path
import shutil
import tempfile
import unittest
import zipfile

import seed_bundle

REPOSITORY = Path(__file__).resolve().parents[1]


def new_directory():
    # Retain isolated inputs for diagnosis; never clean a workspace or prior run.
    return Path(tempfile.mkdtemp(prefix="coinline-bundle-check-"))


class BundleDeliveryTests(unittest.TestCase):
    def test_repeat_preserves_every_file_and_corrupt_copy_is_not_repaired(self):
        target = new_directory() / "input"
        result = seed_bundle.prepare(REPOSITORY, target)
        self.assertEqual(70, result["recordCount"])
        self.assertEqual(167, result["files"])
        before = {name: (path.read_bytes(), path.stat().st_mtime_ns) for name, path in seed_bundle.files_in(target).items()}
        self.assertEqual(result, seed_bundle.prepare(REPOSITORY, target))
        after = {name: (path.read_bytes(), path.stat().st_mtime_ns) for name, path in seed_bundle.files_in(target).items()}
        self.assertEqual(before, after)
        record = target / "demo-bundle/archived-demo/mt131.bin"
        damaged = bytearray(record.read_bytes())
        damaged[1] ^= 1
        record.write_bytes(damaged)
        with self.assertRaises(ValueError):
            seed_bundle.prepare(REPOSITORY, target)
        self.assertEqual(bytes(damaged), record.read_bytes())

    def test_missing_and_corrupt_archive_are_refused(self):
        repository = new_directory()
        folder = repository / "fixtures/seeds/bundles"
        folder.mkdir(parents=True)
        original = REPOSITORY / "fixtures/seeds/bundles"
        shutil.copyfile(original / "expanded-demo-v2.json", folder / "expanded-demo-v2.json")
        with self.assertRaises(FileNotFoundError):
            seed_bundle.bundled_demo(repository, repository / "expanded")
        descriptor = json.loads((folder / "expanded-demo-v2.json").read_text())
        archive = folder / descriptor["file"]
        damaged = bytearray((original / descriptor["file"]).read_bytes())
        damaged[-1] ^= 1
        archive.write_bytes(damaged)
        with self.assertRaises(ValueError):
            seed_bundle.bundled_demo(repository, repository / "expanded")
        self.assertEqual(bytes(damaged), archive.read_bytes())

    def test_interrupted_input_resumes_without_rewriting_completed_files(self):
        target = new_directory() / "input"
        descriptor = json.loads((REPOSITORY / "fixtures/seeds/bundles/expanded-demo-v2.json").read_text())
        name = "archived-demo/mt131.bin"
        retained = target / "demo-bundle" / name
        retained.parent.mkdir(parents=True)
        with zipfile.ZipFile(REPOSITORY / "fixtures/seeds/bundles" / descriptor["file"]) as archive:
            raw = archive.read(name)
        retained.write_bytes(raw)
        timestamp = retained.stat().st_mtime_ns
        staged = target.with_name(target.name + ".pending-files")
        staged.mkdir()
        evidence = staged / "interrupted.pending"
        evidence.write_bytes(b"partial input remains separate")
        self.assertEqual(70, seed_bundle.prepare(REPOSITORY, target)["recordCount"])
        self.assertEqual(raw, retained.read_bytes())
        self.assertEqual(timestamp, retained.stat().st_mtime_ns)
        self.assertEqual(b"partial input remains separate", evidence.read_bytes())

    def test_unrelated_destination_data_is_preserved(self):
        target = new_directory()
        retained = target / "operator-note.txt"
        retained.write_text("retain this data")
        with self.assertRaises(ValueError):
            seed_bundle.prepare(REPOSITORY, target)
        self.assertEqual("retain this data", retained.read_text())
        remaining = list(target.iterdir())
        self.assertEqual(1, len(remaining))
        self.assertTrue(remaining[0].samefile(retained))

    def test_input_manifest_drift_is_not_overwritten(self):
        target = new_directory() / "input"
        seed_bundle.prepare(REPOSITORY, target)
        manifest = target / "manifest.json"
        changed = manifest.read_bytes() + b"\n"
        manifest.write_bytes(changed)
        with self.assertRaises(ValueError):
            seed_bundle.prepare(REPOSITORY, target)
        self.assertEqual(changed, manifest.read_bytes())

    def test_traversal_is_refused_even_with_a_matching_archive_digest(self):
        repository = new_directory()
        folder = repository / "fixtures/seeds/bundles"
        folder.mkdir(parents=True)
        descriptor = json.loads((REPOSITORY / "fixtures/seeds/bundles/expanded-demo-v2.json").read_text())
        archive = folder / descriptor["file"]
        with zipfile.ZipFile(archive, "x") as output:
            output.writestr("../escape.bin", b"bounded-test")
        raw = archive.read_bytes()
        descriptor["length"] = len(raw)
        descriptor["sha256"] = seed_bundle.digest(raw)
        (folder / "expanded-demo-v2.json").write_text(json.dumps(descriptor))
        with self.assertRaises(ValueError):
            seed_bundle.bundled_demo(repository, repository / "expanded")
        self.assertFalse((repository / "escape.bin").exists())


if __name__ == "__main__":
    unittest.main()
