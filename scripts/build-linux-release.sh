#!/usr/bin/env bash
set -euo pipefail

VERSION="${EARPC_VERSION:-1.1.4}"
SKIP_TESTS="${SKIP_TESTS:-0}"
ARCH_ARG="${1:-auto}"

SCRIPT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
REPO_ROOT="$(cd "${SCRIPT_DIR}/.." && pwd)"
cd "${REPO_ROOT}"

EAR_WEB_INDEX="${REPO_ROOT}/ear-web/res/index.html"
if [[ ! -f "${EAR_WEB_INDEX}" ]]; then
  echo "==> Cloning upstream radiance-project/ear-web into ear-web..."
  git clone --depth 1 https://github.com/radiance-project/ear-web.git "${REPO_ROOT}/ear-web"
fi

if [[ "${SKIP_TESTS}" != "1" ]]; then
  echo "==> Running Linux unit test suite (Release)..."
  dotnet test "src/linux/EarPC.Linux.slnx" -c Release --nologo
fi

DIST_DIR="${REPO_ROOT}/dist/linux"
STAGE_ROOT="${DIST_DIR}/staging"
rm -rf "${STAGE_ROOT}"
mkdir -p "${DIST_DIR}" "${STAGE_ROOT}"

if [[ "${ARCH_ARG}" == "auto" ]]; then
  HOST_ARCH="$(uname -m)"
  if [[ "${HOST_ARCH}" == "aarch64" || "${HOST_ARCH}" == "arm64" ]]; then
    TARGET_RIDS=("linux-arm64")
  else
    TARGET_RIDS=("linux-x64")
  fi
elif [[ "${ARCH_ARG}" == "all" ]]; then
  TARGET_RIDS=("linux-x64" "linux-arm64")
else
  TARGET_RIDS=("${ARCH_ARG}")
fi

publish_variant() {
  local rid="$1"
  local portable="$2"
  local out_dir="$3"
  rm -rf "${out_dir}"
  mkdir -p "${out_dir}"
  dotnet publish "src/linux/EarPC.Linux.App/EarPC.Linux.App.csproj" \
    -c Release \
    -r "${rid}" \
    --self-contained true \
    -p:PortableBuild="${portable}" \
    -p:PublishSingleFile=true \
    -p:EnableCompressionInSingleFile=true \
    -p:IncludeNativeLibrariesForSelfExtract=true \
    -p:DebugType=none \
    -p:DebugSymbols=false \
    -o "${out_dir}"
  chmod 0755 "${out_dir}/NothingEarPC"
}

deb_arch_for_rid() {
  case "$1" in
    linux-x64) echo "amd64" ;;
    linux-arm64) echo "arm64" ;;
    *) echo "amd64" ;;
  esac
}

rpm_arch_for_rid() {
  case "$1" in
    linux-x64) echo "x86_64" ;;
    linux-arm64) echo "aarch64" ;;
    *) echo "x86_64" ;;
  esac
}

appimage_arch_for_rid() {
  case "$1" in
    linux-x64) echo "x86_64" ;;
    linux-arm64) echo "aarch64" ;;
    *) echo "x86_64" ;;
  esac
}

for rid in "${TARGET_RIDS[@]}"; do
  echo "==> Packaging portable tarball for ${rid}..."
  PORTABLE_STAGE="${STAGE_ROOT}/portable-${rid}/NothingEarPC-Portable-${rid}"
  publish_variant "${rid}" "true" "${PORTABLE_STAGE}"
  printf "Portable mode enabled. Settings and WebKit cache are stored in ./data/ beside NothingEarPC.\n" \
    > "${PORTABLE_STAGE}/portable.mode"
  cat > "${PORTABLE_STAGE}/README.txt" <<'EOF'
Nothing Ear (PC) for Linux - Portable Edition
=============================================
Run ./NothingEarPC directly. Settings, remembered Bluetooth devices, and WebKit data are stored in ./data/.

Runtime Dependencies (system libraries):
- GTK 3 (`libgtk-3-0` / `gtk3`)
- WebKitGTK 4.1 (`libwebkit2gtk-4.1-0` / `webkit2gtk4.1` / `webkit2gtk-4.1`; fallback `4.0`)
- BlueZ 5 (`bluez`) + `xdg-utils` + `libicu`
EOF
  cp "icons/dark_mode.png" "${PORTABLE_STAGE}/nothing-ear-pc.png"
  cp "packaging/linux/desktop/nothing-ear-pc.desktop" "${PORTABLE_STAGE}/nothing-ear-pc.desktop"
  tar -C "${STAGE_ROOT}/portable-${rid}" -czf "${DIST_DIR}/NothingEarPC-Portable-${rid}.tar.gz" "NothingEarPC-Portable-${rid}"

  echo "==> Publishing installed payload for ${rid}..."
  INST_STAGE="${STAGE_ROOT}/installed-${rid}"
  publish_variant "${rid}" "false" "${INST_STAGE}"

  if command -v dpkg-deb >/dev/null 2>&1; then
    DEB_ARCH="$(deb_arch_for_rid "${rid}")"
    DEB_ROOT="${STAGE_ROOT}/deb-${DEB_ARCH}"
    rm -rf "${DEB_ROOT}"
    mkdir -p "${DEB_ROOT}/DEBIAN" \
             "${DEB_ROOT}/opt/nothing-ear-pc" \
             "${DEB_ROOT}/usr/bin" \
             "${DEB_ROOT}/usr/share/applications" \
             "${DEB_ROOT}/usr/share/metainfo" \
             "${DEB_ROOT}/usr/share/icons/hicolor/256x256/apps"

    cp -a "${INST_STAGE}/." "${DEB_ROOT}/opt/nothing-ear-pc/"
    chmod 0755 "${DEB_ROOT}/opt/nothing-ear-pc/NothingEarPC"
    ln -s /opt/nothing-ear-pc/NothingEarPC "${DEB_ROOT}/usr/bin/nothing-ear-pc"
    install -m 0644 "packaging/linux/desktop/nothing-ear-pc.desktop" "${DEB_ROOT}/usr/share/applications/nothing-ear-pc.desktop"
    install -m 0644 "packaging/linux/desktop/io.github.mr1124.nothing_ear_pc.metainfo.xml" "${DEB_ROOT}/usr/share/metainfo/io.github.mr1124.nothing_ear_pc.metainfo.xml"
    install -m 0644 "icons/dark_mode.png" "${DEB_ROOT}/usr/share/icons/hicolor/256x256/apps/nothing-ear-pc.png"

    INSTALLED_SIZE="$(du -sk "${DEB_ROOT}/opt" | awk '{print $1}')"
    sed -e "s/\${VERSION}/${VERSION}/g" \
        -e "s/\${DEB_ARCH}/${DEB_ARCH}/g" \
        -e "s/\${INSTALLED_SIZE}/${INSTALLED_SIZE}/g" \
        "packaging/linux/deb/control.in" > "${DEB_ROOT}/DEBIAN/control"
    chmod 0644 "${DEB_ROOT}/DEBIAN/control"
    install -m 0755 "packaging/linux/deb/prerm" "${DEB_ROOT}/DEBIAN/prerm"
    install -m 0755 "packaging/linux/deb/postinst" "${DEB_ROOT}/DEBIAN/postinst"

    dpkg-deb --root-owner-group --build "${DEB_ROOT}" "${DIST_DIR}/NothingEarPC-linux-${DEB_ARCH}.deb"
  fi

  if command -v rpmbuild >/dev/null 2>&1; then
    RPM_ARCH="$(rpm_arch_for_rid "${rid}")"
    RPM_TOP="${STAGE_ROOT}/rpmbuild-${RPM_ARCH}"
    rm -rf "${RPM_TOP}"
    mkdir -p "${RPM_TOP}"/{BUILD,RPMS,SOURCES,SPECS,SRPMS,SOURCES/payload}
    cp -a "${INST_STAGE}/." "${RPM_TOP}/SOURCES/payload/"
    cp "packaging/linux/desktop/nothing-ear-pc.desktop" "${RPM_TOP}/SOURCES/nothing-ear-pc.desktop"
    cp "packaging/linux/desktop/io.github.mr1124.nothing_ear_pc.metainfo.xml" "${RPM_TOP}/SOURCES/io.github.mr1124.nothing_ear_pc.metainfo.xml"
    cp "icons/dark_mode.png" "${RPM_TOP}/SOURCES/nothing-ear-pc.png"
    cp "packaging/linux/rpm/nothing-ear-pc.spec" "${RPM_TOP}/SPECS/nothing-ear-pc.spec"
    rpmbuild --define "_topdir ${RPM_TOP}" --define "_version ${VERSION}" --target "${RPM_ARCH}" -bb "${RPM_TOP}/SPECS/nothing-ear-pc.spec"
    BUILT_RPM="$(find "${RPM_TOP}/RPMS" -name '*.rpm' | head -n 1)"
    if [[ -n "${BUILT_RPM}" ]]; then
      cp "${BUILT_RPM}" "${DIST_DIR}/NothingEarPC-linux-${RPM_ARCH}.rpm"
    fi
  fi

  if command -v appimagetool >/dev/null 2>&1; then
    AI_ARCH="$(appimage_arch_for_rid "${rid}")"
    APPDIR="${STAGE_ROOT}/AppDir-${AI_ARCH}"
    rm -rf "${APPDIR}"
    mkdir -p "${APPDIR}/usr/lib/nothing-ear-pc" "${APPDIR}/usr/bin" \
             "${APPDIR}/usr/share/applications" \
             "${APPDIR}/usr/share/icons/hicolor/256x256/apps"
    cp -a "${INST_STAGE}/." "${APPDIR}/usr/lib/nothing-ear-pc/"
    chmod 0755 "${APPDIR}/usr/lib/nothing-ear-pc/NothingEarPC"
    ln -s ../lib/nothing-ear-pc/NothingEarPC "${APPDIR}/usr/bin/nothing-ear-pc"
    install -m 0755 "packaging/linux/appimage/AppRun" "${APPDIR}/AppRun"
    install -m 0644 "packaging/linux/desktop/nothing-ear-pc.desktop" "${APPDIR}/nothing-ear-pc.desktop"
    install -m 0644 "packaging/linux/desktop/nothing-ear-pc.desktop" "${APPDIR}/usr/share/applications/nothing-ear-pc.desktop"
    install -m 0644 "icons/dark_mode.png" "${APPDIR}/nothing-ear-pc.png"
    install -m 0644 "icons/dark_mode.png" "${APPDIR}/.DirIcon"
    install -m 0644 "icons/dark_mode.png" "${APPDIR}/usr/share/icons/hicolor/256x256/apps/nothing-ear-pc.png"
    ARCH="${AI_ARCH}" appimagetool --no-appstream "${APPDIR}" "${DIST_DIR}/NothingEarPC-${AI_ARCH}.AppImage"
  fi
done

rm -rf "${STAGE_ROOT}"

(
  cd "${DIST_DIR}"
  rm -f SHA256SUMS.txt
  shopt -s nullglob
  FILES=( *.tar.gz *.deb *.rpm *.AppImage )
  if (( ${#FILES[@]} > 0 )); then
    sha256sum "${FILES[@]}" > SHA256SUMS.txt
  fi
)

echo "==> Linux release artifacts in ${DIST_DIR}:"
ls -lh "${DIST_DIR}"
