cmake_minimum_required(VERSION 3.20)
project(rtl8821cu_radio LANGUAGES C CXX)
if(MSVC)
  set(CMAKE_MSVC_RUNTIME_LIBRARY "MultiThreaded$<$<CONFIG:Debug>:Debug>")
endif()
set(CMAKE_CXX_STANDARD 20)
set(CMAKE_CXX_STANDARD_REQUIRED ON)
set(DVR "${CMAKE_CURRENT_SOURCE_DIR}/../deps/devourer")
if(WIN32)
set(USB "${CMAKE_CURRENT_SOURCE_DIR}/../deps/libusb-1.0.30")
add_library(libusb STATIC IMPORTED)
set_target_properties(libusb PROPERTIES
  IMPORTED_LOCATION "${USB}/build/v143/x64/Release/lib/libusb-1.0.lib"
  INTERFACE_INCLUDE_DIRECTORIES "${USB}/libusb")
else()
  find_package(PkgConfig REQUIRED)
  pkg_check_modules(LIBUSB REQUIRED IMPORTED_TARGET libusb-1.0)
  add_library(libusb ALIAS PkgConfig::LIBUSB)
endif()
find_package(Threads REQUIRED)
# Same generation-independent and Jaguar2 source groups as the pinned upstream
# CMake file, with only the RTL8821C backend selected. Apply the local HAL
# correction with scripts/Apply-RadioPatches.ps1 before configuring/building.
set(CORE HalmacCfgParam.cpp ParsedRadioPacket.cpp Radiotap.c RadiotapBuilder.cpp
  RtlAdapter.cpp UsbTransport.cpp UsbDeviceLock.cpp UsbOpen.cpp TxMode.cpp
  TxPower.cpp LinkHealth.cpp SignalStop.cpp WiFiDriver.cpp LaCapture.cpp
  PhyTableLoader.cpp chanmig/ChannelScore.cpp chanmig/MigGate.cpp sensing/SenseWindow.cpp)
set(JAGUAR RtlJaguar2Device.cpp HalJaguar2.cpp HalmacJaguar2Fw.cpp
  HalmacJaguar2MacInit.cpp Phy8822bTables.cpp Halrf8822b.cpp Phy8821cTables.cpp Halrf8821c.cpp)
list(TRANSFORM CORE PREPEND "${DVR}/src/")
list(TRANSFORM JAGUAR PREPEND "${DVR}/src/jaguar2/")
add_library(devourer STATIC ${CORE} ${JAGUAR}
  "${DVR}/hal/hal8821c_fw.c" "${DVR}/hal/phydm/rtl8821c/Hal8821c_PhyTables.c")
target_include_directories(devourer PUBLIC "${DVR}/src" "${DVR}/hal"
  "${DVR}/hal/phydm/rtl8821c" "${DVR}/hal/phydm/rtl8822b")
target_compile_definitions(devourer PUBLIC DEVOURER_HAVE_JAGUAR2=1
  DEVOURER_HAVE_JAGUAR2_8821C=1 NOMINMAX _CRT_SECURE_NO_WARNINGS)
target_link_libraries(devourer PUBLIC libusb Threads::Threads)
if(MSVC)
  target_compile_options(devourer PUBLIC /utf-8)
endif()
add_executable(radio_probe radio_probe.cpp)
target_include_directories(radio_probe PRIVATE "${DVR}/examples/common")
target_link_libraries(radio_probe PRIVATE devourer)
if(WIN32)
add_executable(devourer-bridge ../src/radio/devourer/bridge.cpp)
target_include_directories(devourer-bridge PRIVATE "${DVR}/examples/common")
target_link_libraries(devourer-bridge PRIVATE devourer)
else()
  message(STATUS "Linux builds the shared RTL8821CU library and diagnostic probe; no AirDrop daemon yet")
endif()
enable_testing()
add_executable(target_device_test ../installer/target_device_test.c)
add_test(NAME target_device_selection COMMAND target_device_test)
add_test(NAME reject_invalid_channel COMMAND radio_probe --listen 999 1)
set_tests_properties(reject_invalid_channel PROPERTIES WILL_FAIL TRUE)
