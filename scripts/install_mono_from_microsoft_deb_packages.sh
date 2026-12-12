#!/usr/bin/env bash
set -euxo pipefail

# Detect Ubuntu version
source /etc/os-release
UBUNTU_VERSION=$VERSION_ID

# The download.mono-project.com repo (behind Azure Front Door) occasionally
# replies 403 to requests coming from GitHub Actions' egress IPs (and possibly
# others). This is a transient server-side error: apt cannot work around it
# ('Acquire::Retries' does not help here, and '--fix-missing' is unrelated: it
# only makes 'apt install' skip .deb files that failed to download), so we just
# retry the whole apt invocation with exponential backoff before giving up.
#
# The backoff is exponential (10s, 20s, 40s, 80s, 160s, 320s -> ~10 minutes
# total across 6 attempts) with a random jitter added on top to avoid several
# CI jobs hammering the edge in lockstep and getting 403'd together.
retry() {
    local attempt max_attempts=6 base=10 delay
    for attempt in $(seq 1 "$max_attempts"); do
        if "$@"; then
            return 0
        fi
        if [[ $attempt -ge $max_attempts ]]; then
            break
        fi
        delay=$((base << (attempt - 1)))
        delay=$((delay + RANDOM % (delay / 2 + 1)))
        echo "command failed (attempt $attempt/$max_attempts), retrying in ${delay}s: $*" >&2
        sleep "$delay"
    done
    echo "command still failing after $max_attempts attempts: $*" >&2
    return 1
}

# required by curl and gpg
retry apt install --yes curl gnupg2 dirmngr ca-certificates

# taken from http://www.mono-project.com/download/stable/#download-lin
curl -fsSL "https://keyserver.ubuntu.com/pks/lookup?op=get&search=0x3FA7E0328081BFF6A14DA29AA6A19B38D3D831EF" | gpg --dearmor | tee /usr/share/keyrings/mono-official-archive-keyring.gpg > /dev/null
echo "deb [signed-by=/usr/share/keyrings/mono-official-archive-keyring.gpg] https://download.mono-project.com/repo/ubuntu stable-focal main" | tee /etc/apt/sources.list.d/mono-official-stable.list

if [[ "$UBUNTU_VERSION" == "26.04" ]]; then
    # NOTE: pin the Microsoft repo above the Ubuntu archive for the mono packages:
    # 26.04 ships a higher-versioned mono (6.14) which doesn't include the
    # mono-gac/mono-xbuild packages anymore, so without this pin 'apt install
    # mono-devel' would resolve to the (incomplete) one from the 26.04 archive
    # instead of the one from this repo, and the packages from both sources cannot
    # be mixed together either.
    #
    # NOTE: don't include 'libgdiplus' in the pin: the one from this repo depends
    # on 'libtiff5' which doesn't exist in 26.04 anymore, but the one from the
    # 26.04 archive (6.1+dfsg) is a higher version anyway and satisfies the
    # 'libgdiplus (>= 2.6.7)' dependency of 'libmono-system-drawing4.0-cil'.
    tee /etc/apt/preferences.d/mono-official-stable <<EOF
Package: mono* libmono* libfsharp* fsharp msbuild* ca-certificates-mono cli-common*
Pin: origin download.mono-project.com
Pin-Priority: 1001
EOF
fi

retry apt update --yes

retry env DEBIAN_FRONTEND=noninteractive apt install --yes ca-certificates-mono mono-devel

# NOTE: do *NOT* join again the apt installation of 'fsharp' with the rest of
# the mono packages, because they have to be installed *before* the 'fsharp' package:
# 'mono-gac' (pulled in by 'mono-devel' from the repo above) runs a postinst
# hook that copies the F# framework files (FSharp.Core.dll, FSharp.Build.dll,
# Microsoft.FSharp.Targets, fsc.exe, fsi.exe...) into /usr/lib/mono/4.5/ (the
# cli-common framework install), without which xbuild cannot build the F#
# projects (and 'fsharpi' is broken, too). Therefore we don't install 'fsharp'
# in the same apt transaction as the mono packages, unlike what the script for
# older Ubuntu versions does.
retry env DEBIAN_FRONTEND=noninteractive apt install --yes fsharp

mono --version
