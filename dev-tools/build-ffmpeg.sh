#!/usr/bin/env bash
# Build only the Windows CLI used by the kit. Requires native make/pkg-config,
# NASM, Meson/Ninja and the x86_64-w64-mingw32 cross toolchain on PATH. No downloads.
set -euo pipefail

inputs=$(realpath "$1")
output=$(realpath -m "$2")
mkdir "$output"
cd "$output"
prefix="$output/deps"
target=x86_64-w64-mingw32
jobs=8
if test -n "$(printenv JOBS)"; then jobs=$JOBS; fi

tar -xf "$inputs/libwebp-1.6.0.tar.gz"
tar -xf "$inputs/x264-31e19f92f00c7003fa115047ce50978bc98c3a0d.tar.gz"
tar -xf "$inputs/zlib-1.3.1.tar.gz"
tar -xf "$inputs/dav1d-1.5.3.tar.xz"
tar -xf "$inputs/ffmpeg-9.1.tar.xz"

cd "$output/libwebp-1.6.0"
./configure --host="$target" --prefix="$prefix" --disable-shared --enable-static \
    --disable-gl --disable-sdl --disable-png --disable-jpeg --disable-tiff \
    --disable-gif --disable-wic
make -j"$jobs"
make install

cd "$output/x264-31e19f92f00c7003fa115047ce50978bc98c3a0d"
./configure --host="$target" --cross-prefix="$target-" --prefix="$prefix" \
    --enable-static --disable-cli --disable-opencl
make -j"$jobs"
make install

cd "$output/zlib-1.3.1"
CHOST="$target" ./configure --static --prefix="$prefix"
make -j"$jobs"
make install

cat > "$output/mingw.ini" <<'MINGW'
[binaries]
c = 'x86_64-w64-mingw32-gcc'
ar = 'x86_64-w64-mingw32-ar'
strip = 'x86_64-w64-mingw32-strip'
pkg-config = 'pkg-config'

[host_machine]
system = 'windows'
cpu_family = 'x86_64'
cpu = 'x86_64'
endian = 'little'

[properties]
needs_exe_wrapper = true
MINGW
meson setup "$output/dav1d-build" "$output/dav1d-1.5.3" --cross-file "$output/mingw.ini" \
    --prefix="$prefix" --libdir=lib --default-library=static --buildtype=release \
    -Denable_tools=false -Denable_tests=false
meson compile -C "$output/dav1d-build" -j "$jobs"
meson install -C "$output/dav1d-build"

cd "$output/ffmpeg-9.1"
export PKG_CONFIG_LIBDIR="$prefix/lib/pkgconfig"
./configure --target-os=mingw32 --arch=x86_64 --cross-prefix="$target-" \
    --enable-cross-compile --disable-autodetect --disable-doc \
    --disable-ffplay --disable-ffprobe --disable-debug \
    --enable-gpl --enable-libx264 --enable-libwebp --enable-libdav1d --enable-schannel --enable-zlib \
    --disable-decoder=av1 \
    --pkg-config=pkg-config --pkg-config-flags=--static \
    --extra-cflags="-I$prefix/include" --extra-ldflags="-static -L$prefix/lib"
make -j"$jobs"
"$target-strip" ffmpeg.exe
cp ffmpeg.exe "$output/ffmpeg.exe"
