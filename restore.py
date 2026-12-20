"""Fetch the two large vendor executables for the v0.2 Windows x64 installer."""
import hashlib
from pathlib import Path
import shutil
import subprocess
import tempfile
import zipfile

VENDOR = Path(__file__).resolve().parent / "vendor"
CORE = VENDOR / "mihomo.exe"
RUNTIME = VENDOR / "WebView2-x64.exe"
MIHOMO = "https://github.com/MetaCubeX/mihomo/releases/download/v1.19.34/mihomo-windows-amd64-v1-v1.19.34.zip"
MS = "https://msedge.sf.dl.delivery.mp.microsoft.com/filestreamingservice/files/d12b912b-206f-4527-a4ae-0133f69b69e6/MicrosoftEdgeWebView2RuntimeInstallerX64.exe"
CORE_HASH = "513ec525d782e29e00dd92b25f25623b3811a9b2fc5c51d95e1190bcc7fa0d3c"
ZIP_HASH = "703e325bfeee582f874b06d054eaae55ab7c194645d1835411685aafa85da5ea"
MS_HASH = "6cc7c2c8b4b220aac1d593aa80b1bec425933cfc5c57f2a0156409fc13580e01"


def verify(path, expected):
    with path.open("rb") as stream:
        if hashlib.file_digest(stream, "sha256").hexdigest() != expected:
            raise ValueError(f"Unexpected SHA-256 for {path.name}")
    print(f"Verified {path.name}")


def fetch(url, path, expected):
    subprocess.run(["curl.exe", "--fail", "--location", "--proto", "=https",
                    "--proto-redir", "=https", "--retry", "3", "--connect-timeout",
                    "25", "--output", str(path), url], check=True)
    verify(path, expected)


def main():
    VENDOR.mkdir(exist_ok=True)
    with tempfile.TemporaryDirectory(dir=VENDOR) as temp:
        folder = Path(temp)
        if not CORE.exists():
            archive = folder / "mihomo.zip"
            fetch(MIHOMO, archive, ZIP_HASH)
            with zipfile.ZipFile(archive) as z:
                member, = [p for p in z.namelist() if p.lower().endswith(".exe")]
                with z.open(member) as binary, (folder / CORE.name).open("wb") as out:
                    shutil.copyfileobj(binary, out)
            verify(folder / CORE.name, CORE_HASH)
            (folder / CORE.name).rename(CORE)
        verify(CORE, CORE_HASH)
        if not RUNTIME.exists():
            fetch(MS, folder / RUNTIME.name, MS_HASH)
            (folder / RUNTIME.name).rename(RUNTIME)
        verify(RUNTIME, MS_HASH)


if __name__ == "__main__":
    main()
