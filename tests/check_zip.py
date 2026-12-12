"""Check the release allowlist, checksum, CRC, English payload and extracted executable."""
from pathlib import Path
import hashlib
import subprocess
import sys
import tempfile
import zipfile


def verify(directory):
    zip_path = directory / "10-Million-Pixels-RU.zip"
    checksum = hashlib.sha256(zip_path.read_bytes()).hexdigest()
    if (directory / "SHA256SUMS.txt").read_text().strip() != checksum + "  " + zip_path.name:
        raise ValueError("Wrong ZIP checksum")
    with zipfile.ZipFile(zip_path) as archive, tempfile.TemporaryDirectory() as temp:
        if sorted(archive.namelist()) != ["10MP-RU.exe", "INSTALL.txt", "NOTICE-Mono.Cecil.txt"]:
            raise ValueError("Unexpected ZIP entries")
        if archive.testzip() is not None:
            raise ValueError("CRC error")
        exe = Path(archive.extract("10MP-RU.exe", temp))
        binary = exe.read_bytes()
        for path in (Path(__file__).resolve().parents[1] / "translations").glob("*.tsv"):
            for row in path.read_text(encoding="utf-8").splitlines()[1:]:
                _, en, ru = row.split("\t")
                if len(en) > 18 and en != ru and any(en.encode(enc) in binary for enc in ("utf-8", "utf-16le")):
                    raise ValueError("Unexpected original text from " + path.name)
        subprocess.run([str(exe), "--check"], check=True, timeout=30)
    print("Verified", zip_path.name, checksum)


if __name__ == "__main__":
    verify(Path(sys.argv[1]))
