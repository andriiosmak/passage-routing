"""Check the retained and registry package payloads, allowing the additional signature entry."""
from hashlib import sha256
import sys
from zipfile import ZipFile


def inventory(path):
    records = {}
    with ZipFile(path) as package:
        for member in package.infolist():
            if member.filename in records:
                raise ValueError(f"Repeated member {member.filename}")
            records[member.filename] = sha256(package.read(member)).hexdigest()
    if not records or not any(name.endswith(".nuspec") for name in records):
        raise ValueError("Missing package specification")
    return records


if __name__ == "__main__":
    original = inventory(sys.argv[1])
    published = inventory(sys.argv[2])
    if ".signature.p7s" not in original:
        published.pop(".signature.p7s", None)
    if original != published:
        raise SystemExit("Published package differs from reviewed payload")
