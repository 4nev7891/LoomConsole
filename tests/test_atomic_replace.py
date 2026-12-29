# -*- coding: utf-8 -*-
"""tests/test_atomic_replace.py — 零依赖单元测试：atomic_replace_with_retry / atomic_write_json。"""

import json
import os
import sys
import tempfile
import threading
import time
import unittest
from unittest import mock

BASE_DIR = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, os.path.join(BASE_DIR, "..", "src", "worker"))

import worker_bus as wb  # noqa: E402


def _make_transient_error(winerror: int) -> OSError:
    """构造带 winerror 属性的瞬态 OSError（模拟 Windows 文件锁）。"""
    exc = OSError(13, "transient lock")
    exc.winerror = winerror
    return exc


class AtomicReplaceWithRetryTests(unittest.TestCase):
    def setUp(self):
        self._tmp = tempfile.TemporaryDirectory()
        self.tmp_dir = self._tmp.name
        self.src = os.path.join(self.tmp_dir, "src.json")
        self.dst = os.path.join(self.tmp_dir, "dst.json")
        with open(self.src, "w", encoding="utf-8") as fh:
            fh.write('{"ok": true}')
        with open(self.dst, "w", encoding="utf-8") as fh:
            fh.write('{"old": true}')

    def tearDown(self):
        self._tmp.cleanup()

    def test_succeeds_after_permission_error_winerror5(self):
        real_replace = os.replace
        state = {"calls": 0}

        def fake_replace(src, dst):
            state["calls"] += 1
            if state["calls"] <= 2:
                raise PermissionError(5, "Access denied")
            return real_replace(src, dst)

        with mock.patch.object(wb.os, "replace", side_effect=fake_replace), \
                mock.patch.object(wb.time, "sleep") as m_sleep:
            wb.atomic_replace_with_retry(self.src, self.dst)

        with open(self.dst, "r", encoding="utf-8") as fh:
            self.assertEqual(json.load(fh), {"ok": True})
        self.assertEqual(state["calls"], 3)
        self.assertEqual(
            m_sleep.call_args_list,
            [mock.call(0.015), mock.call(0.03)],
        )

    def test_succeeds_after_transient_winerror_32_and_33(self):
        real_replace = os.replace
        for winerror in (32, 33):
            with self.subTest(winerror=winerror):
                state = {"calls": 0}

                def fake_replace(src, dst):
                    state["calls"] += 1
                    if state["calls"] == 1:
                        raise _make_transient_error(winerror)
                    return real_replace(src, dst)

                with open(self.src, "w", encoding="utf-8") as fh:
                    fh.write('{"ok": true}')
                with mock.patch.object(wb.os, "replace", side_effect=fake_replace), \
                        mock.patch.object(wb.time, "sleep") as m_sleep:
                    wb.atomic_replace_with_retry(self.src, self.dst)

                with open(self.dst, "r", encoding="utf-8") as fh:
                    self.assertEqual(json.load(fh), {"ok": True})
                self.assertEqual(state["calls"], 2)
                self.assertEqual(m_sleep.call_count, 1)

    def test_non_transient_error_fails_fast_without_retry(self):
        exc = FileNotFoundError(2, "no such file")
        with mock.patch.object(wb.os, "replace", side_effect=[exc]) as m_replace, \
                mock.patch.object(wb.time, "sleep") as m_sleep:
            with self.assertRaises(FileNotFoundError):
                wb.atomic_replace_with_retry(self.src, self.dst)

        self.assertEqual(m_replace.call_count, 1)
        m_sleep.assert_not_called()

    def test_exhausted_retries_raises_permission_error(self):
        delays = (0.01, 0.02, 0.03)

        def always_locked(src, dst):
            raise PermissionError(5, "locked")

        with mock.patch.object(wb.os, "replace", side_effect=always_locked) as m_replace, \
                mock.patch.object(wb.time, "sleep") as m_sleep:
            with self.assertRaises(PermissionError):
                wb.atomic_replace_with_retry(self.src, self.dst, delays=delays)

        self.assertEqual(m_replace.call_count, len(delays) + 1)
        self.assertEqual(
            [c.args[0] for c in m_sleep.call_args_list],
            list(delays),
        )


class AtomicWriteJsonTests(unittest.TestCase):
    def setUp(self):
        self._tmp = tempfile.TemporaryDirectory()
        self.tmp_dir = self._tmp.name

    def tearDown(self):
        self._tmp.cleanup()

    def test_atomic_write_json_cleans_tmp_on_failure(self):
        path = os.path.join(self.tmp_dir, "job.json")
        exc = OSError(22, "invalid argument")

        with mock.patch.object(wb.os, "replace", side_effect=[exc] * 10):
            with self.assertRaises(OSError):
                wb.atomic_write_json(path, {"a": 1})

        leftovers = [n for n in os.listdir(self.tmp_dir) if ".tmp." in n]
        self.assertEqual(leftovers, [])

    def test_concurrent_atomic_write_json_stress(self):
        path = os.path.join(self.tmp_dir, "stress.json")
        errors = []
        stop_readers = threading.Event()
        n_writers, n_writes, n_readers = 4, 15, 2

        def writer(tid):
            try:
                for i in range(n_writes):
                    wb.atomic_write_json(
                        path,
                        {"thread": tid, "i": i, "payload": "并发数据" * 8},
                    )
            except BaseException as exc:  # noqa: BLE001
                errors.append(exc)

        def reader():
            try:
                while not stop_readers.is_set():
                    try:
                        if os.path.exists(path):
                            with open(path, "r", encoding="utf-8") as fh:
                                data = json.load(fh)
                            if not isinstance(data, dict):
                                raise AssertionError("reader saw non-dict JSON")
                    except FileNotFoundError:
                        pass
                    except PermissionError:
                        pass
                    time.sleep(0.001)
            except BaseException as exc:  # noqa: BLE001
                errors.append(exc)

        threads = (
            [threading.Thread(target=writer, args=(t,), name=f"w{t}") for t in range(n_writers)]
            + [threading.Thread(target=reader, name=f"r{r}") for r in range(n_readers)]
        )
        for t in threads:
            t.start()
        for t in threads[:n_writers]:
            t.join()
        stop_readers.set()
        for t in threads[n_writers:]:
            t.join()

        self.assertEqual(errors, [])
        with open(path, "r", encoding="utf-8") as fh:
            final = json.load(fh)
        self.assertIsInstance(final, dict)
        self.assertIn("thread", final)
        self.assertIn("i", final)


if __name__ == "__main__":
    unittest.main(verbosity=2)