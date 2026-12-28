# Release the Unity SDK

The [OpenUPM package](https://openupm.com/packages/io.bearound.sdk/) tracks Git tags from this repository. OpenUPM builds the package from the tagged root manifest. The GitHub release includes a separate tarball for direct downloads.

1. Set the new stable version in `package.json` and add a matching `## X.Y.Z` entry to `CHANGELOG.md`. Update both installation methods in `README.md` and the Git URL and version in `AI-AGENT-SETUP.md`. Keep `author.email` up to date. OpenUPM publishes this contact in the package manifest.
2. From the repository root, run the following checks in a clean checkout. The package check requires Node.js and npm. The dashboard checks require Python 3 and the Unity Editor.

   ```sh
   version=$(node -p "require('./package.json').version")
   tag="v$version"
   out=$(mktemp -d)
   node .github/scripts/pack.mjs "$tag" "$out"
   python3 TestProject~/Checks/verify.py
   python3 TestProject~/Checks/verify.py --tarball "$out/io.bearound.sdk-$version.tgz"
   ```

3. Merge the reviewed changes into `main`. Create and push a new annotated tag on that exact merge commit. The release format is `vMAJOR.MINOR.PATCH`. Do not move a published tag.

   ```sh
   git fetch origin main --tags
   git tag -a "$tag" "${REVIEWED_COMMIT:?Set REVIEWED_COMMIT to the reviewed merge SHA}" -m "BeAround Unity SDK $tag"
   git push origin "refs/tags/$tag"
   ```

4. Check [Release Unity SDK](https://github.com/Bearound/bearound-unity-sdk/actions/workflows/release.yml). The workflow validates the archive, creates the GitHub release and asks OpenUPM to scan the tag using GitHub OIDC. The registry also discovers tags independently. A mismatch in the workflow cannot retract a tag that OpenUPM has already found.
5. Once indexed, verify the two published sources from a checkout of the tag.

   ```sh
   python3 TestProject~/Checks/verify.py --git
   python3 TestProject~/Checks/verify.py --openupm
   ```

If indexing times out, inspect the registry and rerun the failed job for the same tag. Use a new version for package changes. Never place a business token in a release or in a workflow secret for these checks.
