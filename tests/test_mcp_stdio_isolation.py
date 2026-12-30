# -*- coding: utf-8 -*-
"""tests/test_mcp_stdio_isolation.py — Zero-dependency unit tests for stdio isolation
hardening in local_worker_mcp.py.

Covers:
  * ensure_backend_ready: Popen detaches stdin/stdout/stderr and uses close_fds=True
  * _run_local_worker: subprocess.run passes stdin=subprocess.DEVNULL
  * _tool_dispatch_local_worker verify_cmd: subprocess.run passes stdin=subprocess.DEVNULL

Pure Python 3.10+ standard library only (unittest / unittest.mock). No pytest.
"""

import json
import os
import subprocess
import sys
import tempfile
import unittest
from unittest import mock

# Make src/worker importable without installing the package.
_HERE = os.path.dirname(os.path.abspath(__file__))
_SRC_WORKER = os.path.normpath(os.path.join(_HERE, "..", "src", "worker"))
if _SRC_WORKER not in sys.path:
    sys.path.insert(0, _SRC_WORKER)

import local_worker_mcp as mcp  # noqa: E402


class TestStdioIsolation(unittest.TestCase):
    """Verify all child-process launches detach stdin and isolate file descriptors."""

    def test_ensure_backend_ready_detaches_stdin_and_closes_fds(self):
        """Popen for start_cmd must use DEVNULL stdio and close_fds=True."""
        health_seq = [None, {"reachable": True, "loaded": True}]
        cfg = {"base_url": "http://127.0.0.1:8001", "start_cmd": "echo hi"}

        with mock.patch.object(mcp, "_probe_health", side_effect=health_seq) as probe, \
                mock.patch.object(mcp.subprocess, "Popen") as popen, \
                mock.patch.object(mcp.time, "sleep"):
            ok, reason = mcp.ensure_backend_ready(cfg)

        self.assertEqual((ok, reason), (True, "auto_started"))
        self.assertEqual(probe.call_count, 2)
        self.assertTrue(popen.called, "Popen was not invoked for start_cmd")

        kwargs = popen.call_args.kwargs
        self.assertIs(kwargs["stdin"], subprocess.DEVNULL)
        self.assertIs(kwargs["stdout"], subprocess.DEVNULL)
        self.assertIs(kwargs["stderr"], subprocess.DEVNULL)
        self.assertTrue(kwargs["close_fds"])

    def test_run_local_worker_uses_devnull_stdin(self):
        """_run_local_worker must pass stdin=subprocess.DEVNULL to subprocess.run."""
        dummy = subprocess.CompletedProcess(args=[], returncode=0, stdout="ok", stderr="")

        with mock.patch.object(mcp.subprocess, "run", return_value=dummy) as run:
            rc, out, err, metrics = mcp._run_local_worker(
                ["py", "w.py"], "hello", [], timeout_sec=30
            )

        self.assertEqual(rc, 0)
        self.assertEqual(out, "ok")
        self.assertEqual(err, "")
        self.assertEqual(metrics, {})
        self.assertTrue(run.called)

        kwargs = run.call_args.kwargs
        self.assertIs(kwargs["stdin"], subprocess.DEVNULL)

    def test_verify_cmd_uses_devnull_stdin(self):
        """verify_cmd inside _tool_dispatch_local_worker must use DEVNULL stdin."""
        worker_stdout = "```python\nprint(1)\n```\nSTATUS: DONE\n"
        worker_metrics = {
            "job_id": "J-1",
            "status": "DONE",
            "completion_tokens": 10,
        }
        verify_result = subprocess.CompletedProcess(
            args=[], returncode=0, stdout=b"ok", stderr=b""
        )

        with tempfile.TemporaryDirectory() as tmp_dir:
            target = os.path.join(tmp_dir, "out.py")
            args = {
                "task": "Write a hello module.",
                "write_to_file": target,
                "verify_cmd": "echo ok",
                "auto_start": True,
                "open_console": False,
                "return_content": False,
                "caller": "unit-test",
            }

            class _FakePopen:
                pid = 12345
                returncode = 0
                _handle = 0

                def communicate(self, timeout=None):
                    return (b"ok", b"")

                def kill(self):
                    pass

            with mock.patch.object(
                mcp, "ensure_backend_ready", return_value=(True, "already_ready")
            ), \
                    mock.patch.object(
                        mcp, "_run_local_worker",
                        return_value=(0, worker_stdout, "", worker_metrics),
                    ), \
                    mock.patch.object(
                        mcp.wg.subprocess, "Popen", return_value=_FakePopen()
                    ) as popen, \
                    mock.patch.object(mcp.wb, "record_verify") as record_verify, \
                    mock.patch.object(
                        mcp.wb, "load_backend_config",
                        return_value={"live_jobs_dir": tmp_dir},
                    ), \
                    mock.patch.object(mcp, "load_worker_timeout_sec", return_value=300):
                result_json = mcp._tool_dispatch_local_worker(args)

            result = json.loads(result_json)
            self.assertTrue(result.get("ok"), f"dispatch not ok: {result}")
            self.assertEqual(
                os.path.normcase(os.path.realpath(result.get("written_file") or "")),
                os.path.normcase(os.path.realpath(target)),
            )
            self.assertTrue(result.get("verify_passed"))
            self.assertTrue(os.path.isfile(target))

        # workspace_guard.run_managed_command must invoke Popen with DEVNULL stdin.
        self.assertTrue(popen.called, "verify_cmd did not invoke workspace_guard Popen")
        kwargs = popen.call_args.kwargs
        self.assertIs(kwargs["stdin"], subprocess.DEVNULL)

        # Verification outcome must be recorded on the job timeline.
        self.assertTrue(record_verify.called)
        recorded = record_verify.call_args.args
        self.assertEqual(recorded[0], tmp_dir)  # live_dir
        self.assertEqual(recorded[1], "J-1")    # job_id
        self.assertEqual(recorded[2], "pass")   # result


if __name__ == "__main__":
    unittest.main(verbosity=2)