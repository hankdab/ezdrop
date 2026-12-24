set(CMAKE_SYSTEM_NAME Linux)
set(CMAKE_SYSTEM_PROCESSOR loongarch64)
set(CMAKE_C_COMPILER loongarch64-linux-gnu-gcc)
set(CMAKE_CXX_COMPILER loongarch64-linux-gnu-g++)
if(DEFINED ENV{EZDROP_SYSROOT})
    set(CMAKE_SYSROOT "$ENV{EZDROP_SYSROOT}")
endif()
# Requires a matching LoongArch64 userspace/sysroot, not a MIPS toolchain.
# Tests must run on the target or with an explicitly configured emulator.
