"""Emit venv RECORD paths for the exact Windows runtime dependency closure."""

import importlib.metadata as metadata
import sys
import tomllib
from pathlib import Path

from packaging.requirements import Requirement
from packaging.utils import canonicalize_name


def records():
    if sys.platform != "win32" or sys.version_info[:2] != (3, 13) or sys.maxsize <= 2**32:
        raise RuntimeError("Build with Windows x64 Python 3.13.")
    site = (Path(sys.prefix) / "Lib" / "site-packages").resolve()
    project = tomllib.loads((Path(__file__).resolve().parents[1] / "pyproject.toml").read_text("utf-8"))["project"]
    pending = [(spec, "") for spec in project["dependencies"] + project["optional-dependencies"]["voice"]]
    seen = set()
    emitted = set()
    while pending:
        spec, extra = pending.pop()
        req = Requirement(spec)
        if req.marker and not req.marker.evaluate({"extra": extra}):
            continue
        name = canonicalize_name(req.name)
        dist = metadata.distribution(name)
        if req.url or not req.specifier.contains(dist.version, prereleases=True):
            raise RuntimeError(f"Unresolved dependency: {name} {dist.version}")
        for enabled in req.extras | {""}:
            if (name, enabled) not in seen:
                seen.add((name, enabled))
                pending.extend((child, enabled) for child in dist.requires or [])
        if name in emitted:
            continue
        emitted.add(name)
        record = next(f for f in dist.files or () if f.as_posix().endswith(".dist-info/RECORD"))
        yield record.locate().resolve(strict=True).relative_to(site).as_posix()


if __name__ == "__main__":
    print(*sorted(records()), sep="\n")
