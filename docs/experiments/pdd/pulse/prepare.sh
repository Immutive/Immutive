#!/usr/bin/env bash
# Run only in an empty, isolated working directory on Linux x64 with Node 24.
set -euo pipefail
if [ -n "$(ls -A)" ]; then echo 'Use an empty working directory.' >&2; exit 1; fi
kit_ref=74543c6415e80b6c2c367ef8100eaeee650cc80d
translator=b569258c78f65366a5591f75f82b558d6f3f52db
fstar=c095e34473bef93c632c80b6db7111b3075626c8
release=https://github.com/githubnext/pdd-kit/releases/download/tools-2026.12.20
curl -fsSL "https://codeload.github.com/githubnext/pdd-kit/tar.gz/$kit_ref" -o kit.tar.gz
curl -fsSL https://registry.npmjs.org/typebox/-/typebox-1.3.27.tgz -o typebox.tgz
curl -fsSL "$release/pal-csharp-$translator-linux-x64.zip" -o pal.zip
curl -fsSL "$release/fstar-$fstar-linux-x64.zip" -o fstar.zip
# Kit source tarball digest observed in this experiment. If GitHub repacks, review before proceeding.
sha256sum -c <<'SUM'
ec107f3701f1fc8559f2279152788c79cf68dbfd1fedddb5041e91624224f042  kit.tar.gz
8447fce2523a5c9086efced27274d24b681cf0325ca3aba5026e56fa2d19468a  pal.zip
fe7a582dd1f2ae5e6f0f80f63378efe8a4c6b88300abc7f8c9361e0a97e18bc1  fstar.zip
SUM
test "$(openssl dgst -sha512 -binary typebox.tgz | openssl base64 -A)" = 'zu+jc1pcy4UiNThxikUr36f0Rybk9PEeCg/NE6adeWr/SKsdNO4EzZHYRDlv2YCVAfj3Odq3dESSo/jNyoBXzA=='
mkdir -p kit "tools/pal-csharp/$translator" "tools/fstar/$fstar"
tar -xzf kit.tar.gz -C kit --strip-components=1
mkdir -p kit/node_modules/@githubnext kit/node_modules/typebox
ln -s ../../packages/natives kit/node_modules/@githubnext/pdd-kit-natives
tar -xzf typebox.tgz --strip-components=1 -C kit/node_modules/typebox
node kit/packages/core/scripts/image-unpack.mjs unzip pal.zip "tools/pal-csharp/$translator"
node kit/packages/core/scripts/image-unpack.mjs unzip fstar.zip "tools/fstar/$fstar"
