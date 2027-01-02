# -*- coding: utf-8 -*-
"""tests/test_savings_ledger.py — unittest coverage for local_worker_mcp.summarize_token_savings."""

import json
import os
import sys
import tempfile
import unittest
from datetime import datetime

_HERE = os.path.dirname(os.path.abspath(__file__))
_SRC_WORKER = os.path.join(os.path.dirname(_HERE), "src", "worker")
if _SRC_WORKER not in sys.path:
    sys.path.insert(0, _SRC_WORKER)

import local_worker_mcp  # noqa: E402
import worker_bus as wb  # noqa: E402


class TestSavingsLedger(unittest.TestCase):
    def setUp(self):
        self._tmp = tempfile.TemporaryDirectory()
        self.data_dir = self._tmp.name
        self.live_dir = os.path.join(self.data_dir, "live", "jobs")
        os.makedirs(self.live_dir, exist_ok=True)
        self.today = datetime.now().strftime("%Y-%m-%d")

    def tearDown(self):
        self._tmp.cleanup()

    def _write_job(self, job_id, prompt_tokens, completion_tokens, cached_tokens, started_at=None):
        job = {
            "job_id": job_id,
            "started_at": started_at or (datetime.now().strftime("%Y-%m-%dT%H:%M:%S")),
            "metrics": {
                "prompt_tokens": prompt_tokens,
                "completion_tokens": completion_tokens,
                "cached_tokens": cached_tokens,
            },
        }
        with open(os.path.join(self.live_dir, f"{job_id}.json"), "w", encoding="utf-8") as fh:
            json.dump(job, fh, ensure_ascii=False)

    def _write_ledger(self, recorded_job_ids, days):
        ledger = {"recorded_job_ids": recorded_job_ids, "days": days}
        with open(os.path.join(self.data_dir, "savings_ledger.json"), "w", encoding="utf-8") as fh:
            json.dump(ledger, fh, ensure_ascii=False)

    def test_no_ledger_falls_back_to_live_jobs(self):
        self._write_job("J-1", 1000, 500, 200)
        result = local_worker_mcp.summarize_token_savings(self.live_dir)
        self.assertEqual(result["total_jobs"], 1)
        self.assertEqual(result["today_jobs"], 1)
        self.assertEqual(result["saved_input_tokens"], 1000)
        self.assertEqual(result["saved_output_tokens"], 500)
        self.assertEqual(result["cached_kv_tokens"], 200)

    def test_deleted_jobs_preserved_by_ledger(self):
        self._write_ledger(
            ["J-old"],
            {self.today: {"jobs": 2, "input_tokens": 5000, "output_tokens": 2000, "cached_tokens": 1000}},
        )
        result = local_worker_mcp.summarize_token_savings(self.live_dir)
        self.assertEqual(result["total_jobs"], 2)
        self.assertEqual(result["today_jobs"], 2)
        self.assertEqual(result["saved_input_tokens"], 5000)
        self.assertEqual(result["saved_output_tokens"], 2000)
        self.assertEqual(result["cached_kv_tokens"], 1000)

    def test_deduplicates_recorded_live_jobs_and_merges_unrecorded(self):
        self._write_ledger(
            ["J-1"],
            {self.today: {"jobs": 1, "input_tokens": 1000, "output_tokens": 400, "cached_tokens": 100}},
        )
        self._write_job("J-1", 1000, 400, 100)
        self._write_job("J-2", 300, 200, 50)
        result = local_worker_mcp.summarize_token_savings(self.live_dir)
        self.assertEqual(result["total_jobs"], 2)
        self.assertEqual(result["saved_input_tokens"], 1300)
        self.assertEqual(result["saved_output_tokens"], 600)
        self.assertEqual(result["cached_kv_tokens"], 150)

    def test_corrupted_ledger_fails_safely(self):
        with open(os.path.join(self.data_dir, "savings_ledger.json"), "w", encoding="utf-8") as fh:
            fh.write("{not valid json,,,")
        self._write_job("J-3", 700, 300, 120)
        try:
            result = local_worker_mcp.summarize_token_savings(self.live_dir)
        except Exception as exc:  # pragma: no cover
            self.fail(f"summarize_token_savings raised on corrupted ledger: {exc}")
        self.assertEqual(result["total_jobs"], 1)
        self.assertEqual(result["saved_input_tokens"], 700)
        self.assertEqual(result["saved_output_tokens"], 300)
        self.assertEqual(result["cached_kv_tokens"], 120)

    def test_failed_and_cancelled_jobs_excluded_from_savings(self):
        self._write_job("J-ok", 800, 400, 100)
        for jid, extra in [
            ("J-failed", {"state": "failed"}),
            ("J-cancelled", {"state": "cancelled"}),
            ("J-verfail", {"state": "done", "verify": {"result": "fail", "note": "bad"}}),
        ]:
            job = {
                "job_id": jid,
                "started_at": datetime.now().strftime("%Y-%m-%dT%H:%M:%S"),
                "metrics": {"prompt_tokens": 9000, "completion_tokens": 5000, "cached_tokens": 1000},
            }
            job.update(extra)
            with open(os.path.join(self.live_dir, f"{jid}.json"), "w", encoding="utf-8") as fh:
                json.dump(job, fh, ensure_ascii=False)
        result = local_worker_mcp.summarize_token_savings(self.live_dir)
        self.assertEqual(result["total_jobs"], 1)
        self.assertEqual(result["saved_input_tokens"], 800)
        self.assertEqual(result["saved_output_tokens"], 400)
        self.assertEqual(result["cached_kv_tokens"], 100)

    def test_record_verify_fail_revokes_already_recorded_ledger_entry(self):
        self._write_job("J-rev", 1200, 600, 300)
        self._write_ledger(
            ["J-rev"],
            {self.today: {"jobs": 1, "input_tokens": 1200, "output_tokens": 600, "cached_tokens": 300}},
        )
        wb.record_verify(self.live_dir, "J-rev", "fail", "regression check")
        result = local_worker_mcp.summarize_token_savings(self.live_dir)
        self.assertEqual(result["total_jobs"], 0)
        self.assertEqual(result["today_jobs"], 0)
        self.assertEqual(result["saved_input_tokens"], 0)
        self.assertEqual(result["saved_output_tokens"], 0)
        self.assertEqual(result["cached_kv_tokens"], 0)
        with open(os.path.join(self.data_dir, "savings_ledger.json"), "r", encoding="utf-8") as fh:
            ledger = json.load(fh)
        self.assertNotIn("J-rev", ledger.get("recorded_job_ids", []))


if __name__ == "__main__":
    unittest.main()