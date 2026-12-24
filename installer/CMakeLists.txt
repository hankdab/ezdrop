cmake_minimum_required(VERSION 3.20)
project(rtl8821cu_usb_setup LANGUAGES C RC)
set(CMAKE_MSVC_RUNTIME_LIBRARY "MultiThreaded$<$<CONFIG:Debug>:Debug>")
set(WDI "${CMAKE_CURRENT_SOURCE_DIR}/../deps/libwdi-1.5.1/libwdi")
# embedder uses ANSI file APIs. A relative ASCII path also works in a Chinese workspace.
set(WDK_DIR "../../../deps/wdk-embed")
add_compile_definitions(ssize_t=intptr_t)
configure_file(config.h.in "${CMAKE_CURRENT_BINARY_DIR}/config.h" @ONLY)
file(WRITE "${CMAKE_CURRENT_BINARY_DIR}/build64.h" "#define BUILD64 1\n")
add_executable(installer_x64 "${WDI}/installer.c")
target_include_directories(installer_x64 PRIVATE "${CMAKE_CURRENT_BINARY_DIR}" "${WDI}")
target_compile_definitions(installer_x64 PRIVATE _CRT_SECURE_NO_WARNINGS)
target_link_libraries(installer_x64 PRIVATE setupapi newdev ole32)
add_executable(wdi_embedder "${WDI}/embedder.c")
target_compile_definitions(wdi_embedder PRIVATE DDKBUILD _CRT_SECURE_NO_WARNINGS)
target_include_directories(wdi_embedder PRIVATE "${CMAKE_CURRENT_BINARY_DIR}" "${WDI}")
set(EMBED "${CMAKE_CURRENT_BINARY_DIR}/embed")
file(MAKE_DIRECTORY "${EMBED}")
foreach(name winusb libusb0 libusbk usbser)
  configure_file("${WDI}/${name}.inf.in" "${EMBED}/${name}.inf.in" COPYONLY)
  configure_file("${WDI}/${name}.cat.in" "${EMBED}/${name}.cat.in" COPYONLY)
endforeach()
add_custom_command(OUTPUT "${EMBED}/embedded.h"
  COMMAND ${CMAKE_COMMAND} -E copy $<TARGET_FILE:installer_x64> "${EMBED}/installer_x64.exe"
  COMMAND $<TARGET_FILE:wdi_embedder> "${EMBED}/embedded.h"
  WORKING_DIRECTORY "${EMBED}" DEPENDS installer_x64 wdi_embedder VERBATIM)
add_executable(rtl8821cu-usb usb_driver.c "${EMBED}/embedded.h"
  "${WDI}/libwdi.c" "${WDI}/libwdi_dlg.c" "${WDI}/logging.c"
  "${WDI}/tokenizer.c" "${WDI}/vid_data.c" "${WDI}/pki.c" "${WDI}/libwdi.rc")
target_include_directories(rtl8821cu-usb PRIVATE "${CMAKE_CURRENT_BINARY_DIR}" "${EMBED}" "${WDI}")
target_compile_definitions(rtl8821cu-usb PRIVATE _CRT_SECURE_NO_WARNINGS)
target_link_libraries(rtl8821cu-usb PRIVATE setupapi ole32 ntdll comctl32 uuid)
