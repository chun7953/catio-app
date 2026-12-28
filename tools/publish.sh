#!/bin/bash
# Builds the committed version of Catio and publishes it in the "updates" branch, which is where Catio looks for updates.
# The tests that need Windows are in .github/workflows/build.yml, this script doesn't run them.
set -euo pipefail

cd "$(git rev-parse --show-toplevel)"
work=$(mktemp -d)
trap 'git worktree remove --force "$work/source" || true; rm -rf "$work"' EXIT

parent=()
build=1
if git ls-remote --exit-code origin refs/heads/updates > /dev/null; then
    git fetch -q origin updates
    parent=(-p "$(git rev-parse FETCH_HEAD)")
    build=$(($(git show FETCH_HEAD:latest.json | jq .build) + 1))
fi

git worktree add -q --detach "$work/source" HEAD
sed -i "s/\"__BUILD_ID__\"/\"$build\"/" "$work/source/DiscordAudioStream/Startup/BuildInfo.cs"
dotnet build "$work/source/DiscordAudioStream/DiscordAudioStream.csproj" -c Release -p:EnforceCodeStyleInBuild=false -v quiet -clp:ErrorsOnly

mkdir -p "$work/Catio"
# The name of the program depends on the edition, but the updates need this one
cp "$work"/source/DiscordAudioStream/bin/Release/net472/Catio*.exe "$work/Catio/Catio.exe"
cp "$work"/source/DiscordAudioStream/bin/Release/net472/Catio*.exe.config "$work/Catio/Catio.exe.config"
cp LICENSE CATIO.md THIRD-PARTY-NOTICES.md "$work/Catio"
(cd "$work" && zip -qr Catio.zip Catio)
sha256=$(sha256sum "$work/Catio.zip" | cut -d ' ' -f 1)
jq -n --argjson build "$build" --arg sha256 "$sha256" --arg commit "$(git rev-parse HEAD)" '$ARGS.named' > "$work/latest.json"

# The branch only contains these two files
zip=$(git hash-object -w "$work/Catio.zip")
json=$(git hash-object -w "$work/latest.json")
tree=$(printf '100644 blob %s\tCatio.zip\n100644 blob %s\tlatest.json\n' "$zip" "$json" | git mktree)
commit=$(git commit-tree "$tree" "${parent[@]}" -m "Catio build $build")
git push -q origin "$commit:refs/heads/updates"
echo "Published build $build"
