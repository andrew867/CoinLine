"""Verify complete input preparation and refusal without replacing operator data."""
import importlib.util
import errno
import json
import os
from pathlib import Path
import tempfile
import unittest

import seed_bundle

REPOSITORY = Path(__file__).resolve().parents[1]
SPEC = importlib.util.spec_from_file_location("complete_seed", Path(__file__).with_name("prepare-complete-seed.py"))
COMPLETE = importlib.util.module_from_spec(SPEC)
SPEC.loader.exec_module(COMPLETE)


class CompletePreparationTests(unittest.TestCase):
    @unittest.skipUnless(os.name == "posix" and Path("/dev/shm").is_dir(), "Requires a real separate Linux filesystem")
    def test_expansion_uses_explicit_staging_on_the_destination_filesystem(self):
        root = Path(tempfile.mkdtemp(prefix="coinline-volume-",dir="/dev/shm"))
        if root.stat().st_dev == REPOSITORY.stat().st_dev:
            if os.environ.get("COINLINE_REQUIRE_SEPARATE_FILESYSTEM_TEST") == "1":
                self.fail("The required separate-filesystem control is unavailable")
            self.skipTest("Source and destination are on the same filesystem")
        cache = root.with_name(root.name + "-expanded")
        staging = root / "staging"
        legacy_staging = cache.parent.with_name(cache.parent.name + ".pending-files")
        if not legacy_staging.exists() and not os.access(legacy_staging.parent, os.W_OK):
            if os.environ.get("COINLINE_REQUIRE_SEPARATE_FILESYSTEM_TEST") == "1":
                self.fail("The required volume-boundary reproduction cannot stage its control")
            self.skipTest("Run the volume-boundary reproduction in its isolated root container")
        # Reproduce the original geometry using actual different filesystems.
        with self.assertRaises(OSError) as failed:
            seed_bundle.bundled_demo(REPOSITORY, cache)
        self.assertEqual(errno.EXDEV, failed.exception.errno)
        retained = {path.name:path.read_bytes() for path in legacy_staging.iterdir()}
        self.assertTrue(retained)
        seed_bundle.bundled_demo(REPOSITORY, cache, staging)
        self.assertEqual(retained,{path.name:path.read_bytes() for path in legacy_staging.iterdir()})
        self.assertEqual(cache.stat().st_dev, staging.stat().st_dev)
        self.assertNotEqual(REPOSITORY.stat().st_dev, cache.stat().st_dev)
        self.assertEqual(167, len(seed_bundle.files_in(cache)))
        for path in seed_bundle.files_in(cache).values():
            self.assertTrue(any(path.samefile(pending) for pending in staging.iterdir()))

    def prepare(self):
        # Preserve temporary evidence; no workspace or run tree is removed.
        root = Path(tempfile.mkdtemp(prefix="coinline-complete-input-"))
        demo = seed_bundle.bundled_demo(REPOSITORY, root / "expanded")
        target = root / "input"
        result = COMPLETE.prepare(REPOSITORY, demo, target)
        return demo, target, result

    def test_complete_input_retains_original_pack_and_separate_correction_without_rewriting_repeat(self):
        demo, target, result = self.prepare()
        files = seed_bundle.files_in(target)
        before = {name: (path.read_bytes(),path.stat().st_mtime_ns) for name,path in files.items()}
        self.assertEqual(result, COMPLETE.prepare(REPOSITORY, demo, target))
        self.assertEqual(before,{name:(path.read_bytes(),path.stat().st_mtime_ns) for name,path in seed_bundle.files_in(target).items()})
        self.assertEqual("coinline-complete-starters-v1", json.loads(files["manifest.json"].read_text())["starterRecipe"])
        for directory in ["gpm103-lab", "card-carrier-inactive", "gpm103-lab-packed-v2"]:
            input_name = "card-carrier-templates" if directory == "card-carrier-inactive" else directory
            for name, source in seed_bundle.files_in(REPOSITORY / "fixtures/tables" / directory).items():
                self.assertEqual(source.read_bytes(),files[input_name + "/" + name].read_bytes())
        for number in (22,134):
            original = files[f"gpm103-lab/mt{number:03}.bin"].read_bytes()
            corrected = files[f"gpm103-lab-packed-v2/mt{number:03}.bin"].read_bytes()
            self.assertEqual(bytes.fromhex("911100911199"),corrected[1:7])
            self.assertEqual([1,2,4,5,6],[index for index,(left,right) in enumerate(zip(original,corrected)) if left != right])
            self.assertEqual(original[7:],corrected[7:])

    def test_changed_destination_is_refused_and_preserved(self):
        demo, target, _ = self.prepare()
        path = target / "gpm103-lab-packed-v2/mt134.bin"
        changed = bytearray(path.read_bytes()); changed[-1] ^= 1
        path.write_bytes(changed)
        with self.assertRaises(ValueError):
            COMPLETE.prepare(REPOSITORY,demo,target)
        self.assertEqual(bytes(changed),path.read_bytes())

    def test_incomplete_destination_is_refused_without_removing_existing_files(self):
        root = Path(tempfile.mkdtemp(prefix="coinline-complete-partial-"))
        demo = seed_bundle.bundled_demo(REPOSITORY,root / "expanded")
        target = root / "input"; target.mkdir()
        retained = target / "operator-note.txt"; retained.write_text("preserve operator data")
        with self.assertRaises(ValueError):
            COMPLETE.prepare(REPOSITORY,demo,target)
        self.assertEqual("preserve operator data",retained.read_text())
        self.assertEqual(["operator-note.txt"],[path.name for path in target.iterdir()])


if __name__ == "__main__":
    unittest.main()
