# -*- coding: utf-8 -*-
"""Tests for P2-2 native Windows WIC .webp decoder & AttachmentProcessor integration."""

from __future__ import annotations

import base64
import os
import subprocess
import sys
import tempfile
import unittest

_REPO_ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
_DIST_EXE = os.path.join(_REPO_ROOT, "dist", "LoomC", "LoomC.exe")

# Valid minimal 1x1 lossless WebP (VP8L) with opaque red pixel (R=255, G=0, B=0, A=255)
# Constructed per RFC 9649 WebP Lossless Bitstream Specification
_WEBP_1X1_RED_B64 = "UklGRh4AAABXRUJQVlA4TBEAAAAvAAAAAAfQ//73v/+BiOh/AAA="


@unittest.skipUnless(sys.platform == "win32" and os.path.isfile(_DIST_EXE), "Requires Windows + built LoomC.exe")
class TestWicWebpDecoder(unittest.TestCase):
    def _run_ps_check(self, ps_body: str) -> str:
        proc = subprocess.run(
            ["powershell.exe", "-NoProfile", "-ExecutionPolicy", "Bypass", "-Command", ps_body],
            capture_output=True,
            text=True,
            timeout=30,
        )
        if proc.returncode != 0:
            self.fail(f"PowerShell WIC check failed (rc={proc.returncode}):\nSTDOUT:\n{proc.stdout}\nSTDERR:\n{proc.stderr}")
        return proc.stdout.strip()

    def test_webp_decode_com_release_and_attachment_pipeline(self):
        with tempfile.TemporaryDirectory() as tmp:
            webp_path = os.path.join(tmp, "sample.webp")
            with open(webp_path, "wb") as fh:
                fh.write(base64.b64decode(_WEBP_1X1_RED_B64))

            bad_webp = os.path.join(tmp, "corrupt.webp")
            with open(bad_webp, "wb") as fh:
                fh.write(b"RIFF\x10\x00\x00\x00WEBPBAD!12345678")

            exe_esc = _DIST_EXE.replace("'", "''")
            wp_esc = webp_path.replace("'", "''")
            bad_esc = bad_webp.replace("'", "''")

            ps = f"""
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Drawing, System.Windows.Forms
[System.Reflection.Assembly]::LoadFrom('{exe_esc}') | Out-Null

# 1. Path & magic detection
if (-not [LoomC.WicWebpDecoder]::IsWebpPath('{wp_esc}')) {{ throw 'IsWebpPath false' }}
if (-not [LoomC.AttachmentProcessor]::IsImagePath('{wp_esc}')) {{ throw 'IsImagePath false for .webp' }}
$rawBytes = [System.IO.File]::ReadAllBytes('{wp_esc}')
if (-not [LoomC.WicWebpDecoder]::HasWebpMagic($rawBytes)) {{ throw 'HasWebpMagic false' }}

# 2. Decode real .webp via WIC -> Format32bppPArgb + verify COM release + no file lock
try {{
    $bmp = [LoomC.WicWebpDecoder]::DecodeFile('{wp_esc}')
    try {{
        if ($bmp.Width -ne 1 -or $bmp.Height -ne 1) {{ throw "Unexpected size: $($bmp.Width)x$($bmp.Height)" }}
        if ($bmp.PixelFormat -ne [System.Drawing.Imaging.PixelFormat]::Format32bppPArgb) {{ throw "Unexpected PixelFormat: $($bmp.PixelFormat)" }}
    }} finally {{
        $bmp.Dispose()
    }}
    $relCount = [LoomC.WicWebpDecoder]::LastReleasedComCount
    if ($relCount -lt 4) {{ throw "Expected >=4 released COM objects, got $relCount" }}

    # 3. AttachmentProcessor.CreateFromPath & EncodeImageDataUrl
    $att = [LoomC.AttachmentProcessor]::CreateFromPath('{wp_esc}')
    if ($att -eq $null -or $att.Kind -ne 'image' -or $att.MimeType -ne 'image/webp' -or $att.MetaText -ne '1x1') {{
        throw "Bad attachment metadata: kind=$($att.Kind) mime=$($att.MimeType) meta=$($att.MetaText)"
    }}
    $dataUrl = [LoomC.AttachmentProcessor]::EncodeImageDataUrl('{wp_esc}', 1024)
    if (-not $dataUrl.StartsWith('data:image/jpeg;base64,')) {{ throw "Unexpected dataUrl prefix" }}

    # 4. File must NOT be locked after decode
    [System.IO.File]::Delete('{wp_esc}')
    if ([System.IO.File]::Exists('{wp_esc}')) {{ throw 'File still exists / locked' }}
    Write-Output "DECODE_OK COM_RELEASED=$relCount"
}} catch [LoomC.WebpCodecMissingException] {{
    # Graceful fallback on systems without WebP Image Extensions
    if ($_.Exception.Message -notmatch 'WebP') {{ throw 'Missing friendly WebP message' }}
    Write-Output "CODEC_MISSING_GRACEFUL"
}}

# 5. Corrupt .webp must fail cleanly without crash and still release COM objects
$gotErr = $false
try {{
    $b2 = [LoomC.WicWebpDecoder]::DecodeFile('{bad_esc}')
    if ($b2 -ne $null) {{ $b2.Dispose() }}
}} catch {{
    $gotErr = $true
    if ([LoomC.WicWebpDecoder]::LastReleasedComCount -lt 2) {{ throw 'COM leak on error path' }}
}}
if (-not $gotErr) {{ throw 'Corrupt WebP should have thrown' }}
Write-Output 'CORRUPT_HANDLED_OK'
"""
            out = self._run_ps_check(ps)
            self.assertIn("CORRUPT_HANDLED_OK", out)
            self.assertTrue("DECODE_OK" in out or "CODEC_MISSING_GRACEFUL" in out, f"Unexpected output: {out}")


if __name__ == "__main__":
    unittest.main()
