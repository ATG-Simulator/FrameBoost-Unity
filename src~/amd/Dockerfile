# Compiler for build.sh: MinGW-w64 and the Vulkan headers DLSSNR-AMD is built with (v1.4.363).
FROM ubuntu:24.04
RUN apt-get update && apt-get install -y --no-install-recommends g++-mingw-w64-x86-64 git ca-certificates && rm -rf /var/lib/apt/lists/*
RUN git clone --depth 1 --branch v1.4.363 https://github.com/KhronosGroup/Vulkan-Headers.git /Vulkan-Headers
CMD ["bash", "/src~/amd/build.sh"]
