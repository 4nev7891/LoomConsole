# -*- coding: utf-8 -*-
import json
import os
import sys
import tempfile
import unittest
from unittest import mock

WORKER_DIR = os.path.abspath(os.path.join(os.path.dirname(__file__), "..", "src", "worker"))
if WORKER_DIR not in sys.path:
    sys.path.insert(0, WORKER_DIR)

import worker_bus as wb


class WorkerBusTest(unittest.TestCase):
    def test_portable_data_env_override(self):
        with tempfile.TemporaryDirectory() as td:
            with mock.patch.dict(os.environ, {"LOCAL_AI_CONSOLE_DATA": td}):
                self.assertEqual(wb.resolve_data_dir(), os.path.abspath(td))
                self.assertEqual(wb.default_backend_file(), os.path.join(os.path.abspath(td), "backend.json"))
            with mock.patch.dict(os.environ, {"LOOMC_DATA": td, "LOCAL_AI_CONSOLE_DATA": ""}):
                self.assertEqual(wb.resolve_data_dir(), os.path.abspath(td))

    def test_atomic_write_retries_permission_error(self):
        with tempfile.TemporaryDirectory() as td:
            target = os.path.join(td, "state.json")
            real_replace = os.replace
            calls = {"n": 0}

            def flaky_replace(src, dst):
                calls["n"] += 1
                if calls["n"] < 3:
                    raise PermissionError(5, "Access denied")
                return real_replace(src, dst)

            with mock.patch("worker_bus.os.replace", side_effect=flaky_replace):
                wb.atomic_write_json(target, {"ok": True, "tries": 3})

            self.assertEqual(calls["n"], 3)
            with open(target, "r", encoding="utf-8") as fh:
                self.assertEqual(json.load(fh), {"ok": True, "tries": 3})

    def test_infer_project_uses_git_root(self):
        with tempfile.TemporaryDirectory() as td:
            repo = os.path.join(td, "awesome-app")
            sub = os.path.join(repo, "src", "core")
            os.makedirs(os.path.join(repo, ".git"), exist_ok=True)
            os.makedirs(sub, exist_ok=True)
            file_path = os.path.join(sub, "main.py")
            with open(file_path, "w", encoding="utf-8") as fh:
                fh.write("# hi\n")
            self.assertEqual(wb.infer_project_name("", [file_path]), "awesome-app")
            self.assertEqual(wb.infer_project_name("explicit", [file_path]), "explicit")

    def test_load_api_key_priority(self):
        with tempfile.TemporaryDirectory() as td:
            kf = os.path.join(td, "secret.txt")
            with open(kf, "w", encoding="utf-8") as fh:
                fh.write("file-key\n")
            cfg = {"api_key": "inline-key", "api_key_file": kf}
            with mock.patch.dict(os.environ, {"LOCAL_WORKER_API_KEY": "env-key"}):
                self.assertEqual(wb.load_api_key(cfg), "env-key")
            with mock.patch.dict(os.environ, {}, clear=True):
                self.assertEqual(wb.load_api_key(cfg), "inline-key")
                self.assertEqual(wb.load_api_key({"api_key_file": kf}), "file-key")

    def test_notify_console_dispatch_respects_env_and_pref(self):
        with tempfile.TemporaryDirectory() as td:
            with mock.patch.dict(os.environ, {"LOCAL_AI_CONSOLE_NO_AUTO_OPEN": "1"}):
                res = wb.notify_console_dispatch("J-1", data_dir=td, console_exe="")
                self.assertFalse(res["triggered"])
                self.assertEqual(res["reason"], "disabled_by_env")

            wb.atomic_write_json(wb.default_prefs_path(td), {"auto_open_on_dispatch": False})
            with mock.patch.dict(os.environ, {"LOCAL_AI_CONSOLE_NO_AUTO_OPEN": ""}):
                res2 = wb.notify_console_dispatch("J-2", data_dir=td, console_exe="")
                self.assertFalse(res2["triggered"])
                self.assertEqual(res2["reason"], "disabled_by_pref")

            wb.atomic_write_json(wb.default_prefs_path(td), {"auto_open_on_dispatch": True})
            with mock.patch.dict(os.environ, {"LOCAL_AI_CONSOLE_NO_AUTO_OPEN": ""}):
                with mock.patch("worker_bus._is_console_running_windows", return_value=False):
                    res3 = wb.notify_console_dispatch("J-3", data_dir=td, console_exe="")
                self.assertTrue(res3["triggered"])
                self.assertEqual(res3["mode"], "signal_only")
            focus_file = wb.default_focus_file(td)
            self.assertTrue(os.path.isfile(focus_file))
            with open(focus_file, "r", encoding="utf-8") as fh:
                data = json.load(fh)
            self.assertEqual(data["job_id"], "J-3")
            self.assertEqual(data["tab"], "jobs")

    def test_notify_console_dispatch_passes_loomc_data_env(self):
        with tempfile.TemporaryDirectory() as td:
            fake_exe = os.path.join(td, "LoomC.exe")
            with open(fake_exe, "wb") as fh:
                fh.write(b"MZ")
            with mock.patch.dict(os.environ, {"LOCAL_AI_CONSOLE_NO_AUTO_OPEN": ""}):
                with mock.patch("worker_bus._is_console_running_windows", return_value=False):
                    with mock.patch("worker_bus.subprocess.Popen") as popen_mock:
                        res = wb.notify_console_dispatch("J-9", data_dir=td, console_exe=fake_exe)
            self.assertTrue(res["triggered"])
            self.assertEqual(res["mode"], "launched")
            popen_mock.assert_called_once()
            kwargs = popen_mock.call_args.kwargs
            self.assertEqual(kwargs["env"]["LOOMC_DATA"], os.path.abspath(td))

    def test_job_recorder_and_verify(self):
        with tempfile.TemporaryDirectory() as td:
            rec = wb.JobRecorder(live_dir=td, caller="codex", project="demo", title="单元测试")
            rec.set_step("generate", "in_progress", "running")
            rec.finish("done", content="OK", status_badge="DONE", metrics={"completion_tokens": 42})
            data = wb.record_verify(td, rec.job_id, "pass", "ok")
            self.assertEqual(data["verify"]["result"], "pass")
            jobs = wb.list_jobs(td)
            self.assertEqual(len(jobs), 1)
            self.assertEqual(jobs[0]["project"], "demo")

    def test_job_recorder_flush_preserves_concurrent_record_verify(self):
        with tempfile.TemporaryDirectory() as td:
            rec = wb.JobRecorder(live_dir=td, caller="antigravity", project="demo", title="竞态验收")
            rec.set_step("generate", "in_progress", "running")
            # Simulate concurrent record_verify before JobRecorder.finish() flushes
            wb.record_verify(td, rec.job_id, "pass", "verified early")
            rec.finish("done", content="OK", status_badge="DONE")
            with open(rec.job_path, "r", encoding="utf-8") as fh:
                final_data = json.load(fh)
            self.assertEqual(final_data.get("state"), "done")
            self.assertEqual(final_data.get("verify", {}).get("result"), "pass")
            verify_steps = [s for s in final_data.get("steps", []) if s.get("id") == "verify"]
            self.assertEqual(len(verify_steps), 1)
            self.assertEqual(verify_steps[0].get("status"), "done")
            self.assertFalse(os.path.exists(rec.job_path + ".lock"))


if __name__ == "__main__":
    unittest.main()
