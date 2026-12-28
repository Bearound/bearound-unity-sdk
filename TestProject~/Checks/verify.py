"""Compile the README example and run player checks in a disposable Unity project."""

import argparse
import json
import os
from pathlib import Path
import re
import shutil
import subprocess
import tempfile


PROJECT = Path(__file__).resolve().parents[1]
ROOT = PROJECT.parent


def verify(work, use_git):
    readme = (ROOT / "README.md").read_text()
    pin = re.search(r"https://github\.com/Bearound/bearound-unity-sdk\.git#([0-9a-f]{40})", readme)
    example = re.search(r"```csharp\n(.*?)\n```", readme, re.S)
    if not pin or not example:
        raise ValueError("Expected a pinned UPM URL and C# example in README.md")

    version = PROJECT / "ProjectSettings/ProjectVersion.txt"
    editor = version.read_text().splitlines()[0].split()[-1]
    unity = os.environ.get("UNITY", f"/Applications/Unity/Hub/Editor/{editor}/Unity.app/Contents/MacOS/Unity")
    for folder in ("Assets/Proof", "Packages", "ProjectSettings"):
        (work / folder).mkdir(parents=True)
    shutil.copy(version, work / "ProjectSettings")
    for pattern in ("*.cs", "*.asmdef"):
        for source in (PROJECT / "Assets/Proof").glob(pattern):
            shutil.copy(source, work / "Assets/Proof")
    shutil.copy(PROJECT / "Checks/PlayerChecks.cs", work / "Assets/Proof")
    (work / "Assets/BeaconExample.cs").write_text(example[1])

    manifest = json.loads((PROJECT / "Packages/manifest.json").read_text())
    deps = manifest["dependencies"]
    deps["io.bearound.sdk"] = pin[0] if use_git else "file:" + ROOT.as_posix()
    # Let the SDK pull in the resolver as a transitive dependency.
    deps.pop("com.unity.external-dependency-manager", None)
    (work / "Packages/manifest.json").write_text(json.dumps(manifest))

    log = work / "checks.log"
    result = subprocess.run([unity, "-batchmode", "-nographics", "-quit",
                             "-projectPath", str(work), "-logFile", str(log),
                             "-executeMethod", "BearoundProof.ProofRunner.VerifyDashboard"])
    output = log.read_text(errors="replace") if log.exists() else ""
    for line in output.splitlines():
        if line.startswith("PASS ") or "error CS" in line or "InvalidOperationException:" in line:
            print(line)
    if result.returncode or "BeAround dashboard checks passed" not in output:
        raise SystemExit("Unity dashboard checks failed. Check the Editor installation and package access.")
    if re.search(r"Asset Packages/io\.bearound\.sdk/.* has no meta file", output):
        raise RuntimeError("The SDK has assets without Unity metadata")
    lock = json.loads((work / "Packages/packages-lock.json").read_text())["dependencies"]
    sdk = lock["io.bearound.sdk"]
    if use_git and (sdk["source"] != "git" or sdk["hash"] != pin[1]):
        raise RuntimeError("The resolved Git revision differs from the README")
    if not use_git and sdk["source"] != "local":
        raise RuntimeError("Expected a local package")
    resolver = lock["com.unity.external-dependency-manager"]
    print("Verified", sdk["version"], "with External Dependency Manager", resolver["version"])


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--git", action="store_true", help="install the README Git revision instead of this checkout")
    args = parser.parse_args()
    with tempfile.TemporaryDirectory(prefix="bearound-unity-") as folder:
        verify(Path(folder), args.git)
