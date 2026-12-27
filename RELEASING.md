# Releasing WinQuickLook

For stable `vX.Y.Z` tags, prepare a **draft** GitHub Release and hand the
Store files to the maintainer. The maintainer operates Partner Center
manually. Publish the draft as Latest **only after the maintainer confirms
general availability of that version in the Microsoft Store**.

[Publish](.github/workflows/publish.yml) builds an Actions artifact for a
stable tag. Tags with a suffix such as `-rc1` follow the separate pre-release
workflow, which attaches unsigned packages to a draft pre-release.

## 1. Select and verify the commit

Use PowerShell 7, Git and an authenticated GitHub CLI from the repository
root. Confirm `origin` and the CLI both target `polymind-inc/WinQuickLook`.
Stop on any failed command. Replace the example version below.

Enter `master` only for a new release from the latest branch tip. For a pinned
release, enter the requested full commit SHA. When resuming, enter the full
SHA from the [release record](#release-record) even if `master` has advanced.

```powershell
$version = '4.0.2'
$tag = "v$version"
$dir = "artifacts/Release-$version"
git fetch origin master --tags
if ($LASTEXITCODE) { throw 'Fetch failed' }
$target = (Read-Host 'Full commit SHA or master').Trim()
$fromMaster = $target -ceq 'master'
if ($fromMaster) { $target = 'origin/master' }
elseif ($target -notmatch '^[0-9a-f]{40}$') { throw 'Expected a full commit SHA or master' }
$sha = git rev-parse --verify "$target^{commit}"
if ($LASTEXITCODE -or (!$fromMaster -and $sha -ne $target)) { throw 'Invalid release commit' }
git log -1 --oneline $sha
git ls-remote origin "refs/tags/$tag" "refs/tags/$tag^{}"
gh release list --limit 10
gh run list --workflow build.yml --branch master --event push --commit $sha
```

- Record the selected SHA. Check the changes since the previous stable tag, including
  language resources, Store copy and any [regression checks](CONTRIBUTING.md#choose-regression-checks).
- Confirm a successful Build for that SHA. Run [local checks](CONTRIBUTING.md#build-and-test)
  and relevant desktop checks as needed. Record any skipped checks.
- Work from a clean checkout of that SHA. If the current branch differs,
  use a separate worktree for the checks, package validation and listings.
  Keep the release files in that checkout until the handoff is complete.
- Check for existing tags, drafts and published releases. If the remote tag
  exists, compare its commit (the `^{}` line for an annotated tag) with
  `$sha`. Stop on a mismatch. Otherwise resume at the first incomplete step.
  Never move a published tag or recreate an existing release.

## 2. Tag and verify the Store upload

Run this block only for a new tag. It rechecks the branch tip only when
you selected `master`.

```powershell
if ($fromMaster) {
    $tip = git ls-remote origin refs/heads/master
    if (!$tip -or ($tip -split '\s+')[0] -ne $sha) { throw 'Recheck origin/master' }
}
git tag -a $tag $sha -m "WinQuickLook $tag"
if ($LASTEXITCODE) { throw 'Tag creation failed' }
git push origin "refs/tags/$tag"
if ($LASTEXITCODE) { throw 'Tag push failed' }
```

For both new and existing tags, verify the remote commit and find the run.

```powershell
git ls-remote origin "refs/tags/$tag^{}"
gh run list --workflow publish.yml --event push --commit $sha
```

Confirm the remote tag resolves to the recorded SHA. Select the **Publish**
run for this exact tag and SHA. Wait for success, including
[`Check.ps1` and the x64 and ARM64 Store build](.github/workflows/build.yml).
The `attach` job is skipped for stable tags. Retry a transient failure on the
same run. If the source needs a fix, use a new version after merging the fix.

```powershell
$runId = Read-Host 'Publish run ID'
$run = gh run view $runId --json workflowName,event,headBranch,headSha,conclusion,url | ConvertFrom-Json
if ($run.workflowName -ne 'Publish' -or $run.event -ne 'push' -or
    $run.headBranch -ne $tag -or $run.headSha -ne $sha -or
    $run.conclusion -ne 'success') { throw 'Check the Publish run' }
$package = "$dir/WinQuickLook_${version}.0_x64_arm64_bundle.msixupload"
if (!(Test-Path -LiteralPath $package)) {
    gh run download $runId --name "WinQuickLook-$version" --dir $dir
    if ($LASTEXITCODE) { throw 'Download failed' }
}
$expected = Read-Host 'SHA-256 from the Store build step'
$verified = ./eng/Test-Store.ps1 -Path $package -Version "$version.0"
if ($verified.Hash -ne $expected.Trim()) { throw 'Store package SHA-256 mismatch' }
```

Use the hash printed for the **.msixupload** in the Store build log.
The artifact ZIP has a different digest. Record `$run.url`, the test results
and `$verified.Hash`. On resume, recheck an existing download before reuse.

## 3. Prepare the draft and the manual handoff

Write `$dir/release-notes.md` with user-visible changes since the last stable
version, the [Store link](https://apps.microsoft.com/detail/9njmtkk6jc0q)
and a full changelog link. For a new draft, run the following command.

```powershell
gh release create $tag --verify-tag --draft --title $tag --notes-file "$dir/release-notes.md"
gh release view $tag --json tagName,isDraft,isPrerelease,assets,url
```

Check that the release is a regular draft with no uploaded assets. Keep
submission files and Partner Center exports private.

For a listing update, follow the [Store listing guide](store/README.md).
Review `WhatsNew` for each locale. A patch can retain existing highlights.
Record any copy changes made after tagging. Use the tagged app to capture
screenshots and check the UI language, cropping and captions in each locale.

```powershell
./store/scripts/Build-Listing.ps1
```

**Existing trailers can be removed by empty fields.** If trailers exist,
use `-ExportCsv` with a current full export. If their status is unknown,
flag the template output for review before import. Keep raw exports outside Git.

Give the maintainer the verified `.msixupload`, the release record and,
when applicable, the generated `WinQuickLook` import folder with its CSV,
localized images and shared artwork. Keep review notes and checksums outside
the import folder. Extract transfer ZIPs before use.

**Pause here for the maintainer.** Report the draft URL, tag, commit, Publish
URL and local file paths. Do not run `eng/Publish-Store.ps1`.

## 4. Submit in Partner Center (maintainer)

1. Check the existing WinQuickLook product (`9NJMTKK6JC0Q`) for pending
   submissions. Confirm the package version exceeds the published versions.
   Keep packages for older Windows versions.
2. If using an Internal package flight, test the candidate before production.
3. Upload the verified package. Back up current listings before importing
   the `WinQuickLook` folder. Check languages, text, screenshot order,
   leftover images, Super Hero Art and trailers.
4. Review pricing, trial terms, regional overrides and release timing.
   Submit for certification and track the rollout. If rejected, record the
   reason and keep the draft unpublished.
5. Confirm the exact version is available to regular Store users outside the
   flight. Report the version and date. A successful flight, certification
   or scheduled publication alone leaves the GitHub Release in draft.

## 5. Publish on GitHub

After the maintainer confirms general availability, recheck the tag SHA,
draft and Store version. Verify that this is still the newest stable version
before marking it Latest. Publish the existing draft once.

```powershell
gh release edit $tag --draft=false --latest
gh release view $tag --json tagName,isDraft,isPrerelease,url
gh release list --limit 5
```

Confirm the public release URL, both flags set to false and the Latest badge.
Update the release record. Include the public URL in the handoff for any
associated tracking issue.

## Release record

Copy this list to `artifacts/Release-<version>/checklist.md` and fill it in
as each step completes. Leave outstanding steps unchecked between sessions.

- [ ] Version, previous stable tag, commit SHA, Build URL and regression results
- [ ] Remote tag SHA, Publish URL, package filename and SHA-256 verification
- [ ] Draft URL, package and listing paths, locale count and trailer status
- [ ] Internal flight result if used, submission and certification status
- [ ] Maintainer confirmation of Store general availability, version and date
- [ ] Public GitHub Release URL, Latest status and tracking issue if applicable
