"""Compile the README example and exercise a local or published Unity package."""

import argparse
import json
import os
from pathlib import Path
import shutil
import subprocess
import tempfile


PROJECT = Path(__file__).resolve().parents[1]
ROOT = PROJECT.parent
SDK = "io.bearound.sdk"
REGISTRY = "https://package.openupm.com"


def tag_commit(repository, tag):
    ref = f"refs/tags/{tag}"
    refs = subprocess.check_output(
        ["git", "ls-remote", "--exit-code", repository, ref, ref + "^{}"], text=True)
    # Annotated tags expose both the tag object and the commit it refers to.
    objects = dict((name, sha) for sha, name in (line.split() for line in refs.splitlines()))
    return objects.get(ref + "^{}", objects[ref])


def verify(work, args):
    package = json.loads((ROOT / "package.json").read_text())
    version = package["version"]
    repository = package["repository"]["url"]
    tag = "v" + version
    url = repository + "#" + tag
    readme = (ROOT / "README.md").read_text()
    if url not in readme or REGISTRY not in readme or url not in (ROOT / "AI-AGENT-SETUP.md").read_text():
        raise ValueError("Update the README and integration guide to match the release")
    example = readme.split("```csharp\n", 1)[1].split("\n```", 1)[0]

    project_version = PROJECT / "ProjectSettings/ProjectVersion.txt"
    editor = project_version.read_text().splitlines()[0].split()[-1]
    unity = os.environ.get("UNITY", f"/Applications/Unity/Hub/Editor/{editor}/Unity.app/Contents/MacOS/Unity")
    for folder in ("Assets/Proof", "Packages", "ProjectSettings"):
        (work / folder).mkdir(parents=True)
    shutil.copy(project_version, work / "ProjectSettings")
    for pattern in ("*.cs", "*.asmdef"):
        for source in (PROJECT / "Assets/Proof").glob(pattern):
            shutil.copy(source, work / "Assets/Proof")
    shutil.copy(PROJECT / "Checks/PlayerChecks.cs", work / "Assets/Proof")
    (work / "Assets/BeaconExample.cs").write_text(example)

    manifest = json.loads((PROJECT / "Packages/manifest.json").read_text())
    deps = manifest["dependencies"]
    if args.git:
        expected = "git"
        commit = tag_commit(repository, tag)
        deps[SDK] = url
    elif args.openupm:
        expected = "registry"
        manifest["scopedRegistries"] = [{"name": "OpenUPM", "url": REGISTRY, "scopes": [SDK]}]
        deps[SDK] = version
    elif args.tarball:
        expected = "local-tarball"
        deps[SDK] = "file:" + args.tarball.resolve(strict=True).as_posix()
    else:
        expected = "local"
        deps[SDK] = "file:" + ROOT.as_posix()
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
    if any("Asset Packages/io.bearound.sdk/" in line and "has no meta file" in line for line in output.splitlines()):
        raise RuntimeError("The SDK has assets without Unity metadata")
    lock = json.loads((work / "Packages/packages-lock.json").read_text())["dependencies"]
    sdk = lock[SDK]
    if sdk["source"] != expected:
        raise RuntimeError(f"Expected {expected} but got {sdk['source']}")
    if args.git and sdk["hash"] != commit:
        raise RuntimeError("The resolved commit differs from the release tag")
    if args.openupm and (sdk["version"] != version or sdk["url"].rstrip("/") != REGISTRY):
        raise RuntimeError("Unexpected OpenUPM version or registry URL")
    resolver = lock["com.unity.external-dependency-manager"]
    print("Verified", sdk["version"], "with External Dependency Manager", resolver["version"])


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    source = parser.add_mutually_exclusive_group()
    source.add_argument("--git", action="store_true", help="install the published Git tag")
    source.add_argument("--openupm", action="store_true", help="install from the OpenUPM registry")
    source.add_argument("--tarball", type=Path, help="install a local release archive")
    options = parser.parse_args()
    with tempfile.TemporaryDirectory(prefix="bearound-unity-") as folder:
        verify(Path(folder), options)
