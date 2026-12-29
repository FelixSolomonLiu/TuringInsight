#!/usr/bin/env bash
# SPDX-License-Identifier: GPL-3.0-or-later
# Packages self-contained TuringInsight Linux binaries into .tar.gz, and when
# dpkg-deb / appimagetool are installed, also builds .deb and .AppImage packages.
set -euo pipefail

SCRIPT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
REPO_ROOT="$(cd "${SCRIPT_DIR}/.." && pwd)"
RID="${1:-linux-x64}"
VERSION="$(grep -oPm1 '(?<=<TuringInsightVersion>)[^<]+' "${REPO_ROOT}/Directory.Build.props")"
REVISION="$(grep -oPm1 '(?<=<TuringInsightRevision>)[^<]+' "${REPO_ROOT}/Directory.Build.props")"
OUT_DIR="${REPO_ROOT}/outputs/linux-packages"
STAGE_DIR="${OUT_DIR}/stage-${RID}"

rm -rf "${STAGE_DIR}"
mkdir -p "${STAGE_DIR}" "${OUT_DIR}"

echo "Publishing TuringInsight ${VERSION}+r${REVISION} for ${RID}..."
dotnet publish "${REPO_ROOT}/src/HardwareDashboard.UI/HardwareDashboard.UI.csproj" \
  -f net10.0 -r "${RID}" -c Release --self-contained true \
  -p:PublishSingleFile=false -o "${STAGE_DIR}"

dotnet publish "${REPO_ROOT}/src/HardwareDashboard.Agent/HardwareDashboard.Agent.csproj" \
  -f net10.0 -r "${RID}" -c Release --self-contained true \
  -p:PublishSingleFile=false -o "${STAGE_DIR}"

chmod +x "${STAGE_DIR}/TuringInsight" "${STAGE_DIR}/TuringInsight.Agent"

# Build & bundle native C++20 engine + fan guard when building natively on the target arch.
HOST_ARCH="$(uname -m)"
if [[ ( "${HOST_ARCH}" == "x86_64" && "${RID}" == "linux-x64" ) || ( "${HOST_ARCH}" == "aarch64" && "${RID}" == "linux-arm64" ) ]]; then
  if command -v cmake >/dev/null 2>&1 && command -v g++ >/dev/null 2>&1; then
    echo "Building native C++20 binaries for ${RID}..."
    chmod +x "${REPO_ROOT}/scripts/build-native.sh"
    "${REPO_ROOT}/scripts/build-native.sh"
    NATIVE_BUILD="${REPO_ROOT}/native/build-linux"
    if [[ -f "${NATIVE_BUILD}/libturing_native.so" ]]; then
      cp "${NATIVE_BUILD}/libturing_native.so" "${STAGE_DIR}/libturing_native.so"
    fi
    if [[ -f "${NATIVE_BUILD}/turing_fan_guard" ]]; then
      cp "${NATIVE_BUILD}/turing_fan_guard" "${STAGE_DIR}/turing_fan_guard"
      chmod +x "${STAGE_DIR}/turing_fan_guard"
    fi
    if [[ -f "${NATIVE_BUILD}/turing_hud" ]]; then
      cp "${NATIVE_BUILD}/turing_hud" "${STAGE_DIR}/turing_hud"
      chmod +x "${STAGE_DIR}/turing_hud"
    fi
    if [[ -f "${NATIVE_BUILD}/turing_daemon" ]]; then
      cp "${NATIVE_BUILD}/turing_daemon" "${STAGE_DIR}/turing_daemon"
      chmod +x "${STAGE_DIR}/turing_daemon"
    fi
  else
    echo "Warning: cmake or g++ not found; skipping native C++20 build (managed fallback remains active)."
  fi
fi

# Remove unneeded debug symbol files to keep packages lean.
find "${STAGE_DIR}" -type f -name '*.pdb' -delete

# Portable tar.gz with clean versioned top-level directory (works on every Linux distribution)
TAR_TOP="TuringInsight-${VERSION}-${RID}-r${REVISION}"
TAR_NAME="${TAR_TOP}.tar.gz"
rm -rf "${OUT_DIR}/${TAR_TOP}"
cp -a "${STAGE_DIR}" "${OUT_DIR}/${TAR_TOP}"
tar -C "${OUT_DIR}" -czf "${OUT_DIR}/${TAR_NAME}" "${TAR_TOP}"
rm -rf "${OUT_DIR}/${TAR_TOP}"
echo "Created ${OUT_DIR}/${TAR_NAME}"

# Debian / Ubuntu .deb package (when dpkg-deb is available)
if command -v dpkg-deb >/dev/null 2>&1; then
  DEB_ARCH="amd64"
  if [[ "${RID}" == "linux-arm64" ]]; then DEB_ARCH="arm64"; fi
  DEB_ROOT="${OUT_DIR}/deb-${RID}"
  rm -rf "${DEB_ROOT}"
  mkdir -p "${DEB_ROOT}/DEBIAN" \
           "${DEB_ROOT}/usr/lib/turing-insight" \
           "${DEB_ROOT}/usr/bin" \
           "${DEB_ROOT}/usr/share/applications" \
           "${DEB_ROOT}/usr/share/icons/hicolor/256x256/apps" \
           "${DEB_ROOT}/usr/share/polkit-1/actions"

  cp -a "${STAGE_DIR}/." "${DEB_ROOT}/usr/lib/turing-insight/"
  ln -sf /usr/lib/turing-insight/TuringInsight "${DEB_ROOT}/usr/bin/turing-insight"
  cp "${REPO_ROOT}/packaging/linux/turing-insight.desktop" "${DEB_ROOT}/usr/share/applications/"
  cp "${REPO_ROOT}/packaging/linux/io.turinginsight.fancontrol.policy" "${DEB_ROOT}/usr/share/polkit-1/actions/"
  cp "${REPO_ROOT}/src/HardwareDashboard.UI/Assets/turing-insight-logo.png" \
     "${DEB_ROOT}/usr/share/icons/hicolor/256x256/apps/turing-insight.png" 2>/dev/null || true

  cat > "${DEB_ROOT}/DEBIAN/control" <<EOF
Package: turing-insight
Version: ${VERSION}-${REVISION}
Section: utils
Priority: optional
Architecture: ${DEB_ARCH}
Maintainer: TuringInsight Contributors <https://github.com/FelixSolomonLiu/TuringInsight>
Depends: libc6, libgcc-s1, libstdc++6, libfontconfig1, libx11-6, libxext6, libxrandr2, libxi6, libcairo2, libpango-1.0-0, libpangocairo-1.0-0
Recommends: libnotify-bin, smartmontools, policykit-1
Description: Cross-platform hardware telemetry workbench (TuringInsight)
 Read-only CPU/GPU/storage/fan telemetry, 30-day SQLite history, Quick Overview
 (X11 edge-docked / Wayland floating), and Polkit-guarded hwmon PWM fan control.
EOF

  DEB_NAME="turing-insight_${VERSION}-${REVISION}_${DEB_ARCH}.deb"
  dpkg-deb --build --root-owner-group "${DEB_ROOT}" "${OUT_DIR}/${DEB_NAME}"
  echo "Created ${OUT_DIR}/${DEB_NAME}"
fi

# AppImage (when appimagetool is available)
if command -v appimagetool >/dev/null 2>&1; then
  APPDIR="${OUT_DIR}/TuringInsight.AppDir"
  rm -rf "${APPDIR}"
  mkdir -p "${APPDIR}/usr/bin"
  cp -a "${STAGE_DIR}/." "${APPDIR}/usr/bin/"
  cp "${REPO_ROOT}/packaging/linux/turing-insight.desktop" "${APPDIR}/turing-insight.desktop"
  cp "${REPO_ROOT}/src/HardwareDashboard.UI/Assets/turing-insight-logo.png" "${APPDIR}/turing-insight.png" 2>/dev/null || true
  cat > "${APPDIR}/AppRun" <<'EOF'
#!/usr/bin/env bash
HERE="$(dirname "$(readlink -f "$0")")"
exec "${HERE}/usr/bin/TuringInsight" "$@"
EOF
  chmod +x "${APPDIR}/AppRun"
  APPIMAGE_NAME="TuringInsight-${VERSION}-${RID}-${REVISION}.AppImage"
  appimagetool "${APPDIR}" "${OUT_DIR}/${APPIMAGE_NAME}"
  echo "Created ${OUT_DIR}/${APPIMAGE_NAME}"
fi

sha256sum "${OUT_DIR}"/*.{tar.gz,deb,AppImage} 2>/dev/null > "${OUT_DIR}/SHA256SUMS.txt" || true
echo "Done."
