// SPDX-License-Identifier: GPL-2.0-only
// RTL8821CU bring-up probe. No Wi-Fi association, flash writes, or transmitted test frames.
#include <libusb.h>
#include <atomic>
#include <chrono>
#include <cstdio>
#include <cstring>
#include <exception>
#include <stdexcept>
#include <string>
#include <thread>
#include "DeviceSession.h"
#include "RxPacket.h"
#include "SignalStop.h"
#include "WiFiDriver.h"

int main(int argc, char** argv) {
    const bool listen = argc == 4 && !strcmp(argv[1], "--listen");
    const bool identity = argc == 2 && !strcmp(argv[1], "--identity");
    if (!listen && !identity) {
        puts("radio_probe --identity | --listen <6|44|149> <seconds:1..120>");
        return 2;
    }
    int channel = 6, seconds = 10;
    if (listen) {
        try {
            size_t end = 0;
            channel = std::stoi(argv[2], &end);
            if (end != strlen(argv[2])) return 2;
            seconds = std::stoi(argv[3], &end);
            if (end != strlen(argv[3])) return 2;
        } catch (...) { return 2; }
        if ((channel != 6 && channel != 44 && channel != 149) || seconds < 1 || seconds > 120) return 2;
    }
    auto logger = std::make_shared<Logger>();
    logger->set_level(Logger::Level::Info);
    devourer::DeviceSession session(logger);
    try {
        libusb_context* context = nullptr;
        if (libusb_init(&context)) throw std::runtime_error("libusb initialization failed");
        session.adopt_context(context);
        libusb_device** devices = nullptr;
        const auto count = libusb_get_device_list(context, &devices);
        libusb_device* match = nullptr;
        int matches = 0;
        for (ssize_t i = 0; i < count; ++i) {
            libusb_device_descriptor descriptor{};
            if (!libusb_get_device_descriptor(devices[i], &descriptor) &&
                descriptor.idVendor == 0x0bda && descriptor.idProduct == 0xc820) {
                ++matches;
                match = devices[i];
            }
        }
        libusb_device_handle* handle = nullptr;
        const int opened = matches == 1 ? libusb_open(match, &handle) : LIBUSB_ERROR_NO_DEVICE;
        if (devices) libusb_free_device_list(devices, 1);
        if (opened) throw std::runtime_error("Need exactly one accessible 0bda:c820 adapter (WinUSB on Windows; USB permissions on Linux)");
        session.adopt_handle(handle, 2);
        const int interface_number = devourer::find_wifi_interface(handle);
        if (interface_number != 2) throw std::runtime_error("Wi-Fi is not interface 2; refusing this device layout");
#ifndef _WIN32
        // Until the Linux session service owns detach/reattach, diagnostics must
        // not silently take an adapter away from the kernel's network driver.
        if (libusb_kernel_driver_active(handle, 2) == 1)
            throw std::runtime_error("Wi-Fi interface 2 is kernel-bound. Explicitly unbind it before this probe; no kernel driver was detached.");
#endif
        std::shared_ptr<devourer::UsbDeviceLock> lock;
        // A whole-device reset could disturb Bluetooth. Only claim the Wi-Fi interface.
        const int claimed = devourer::claim_interface_then_reset(handle, 2, logger, false, lock);
        if (claimed) throw std::runtime_error(libusb_error_name(claimed));
        session.adopt_lock(lock);
        unsigned char chip_id = 0;
        const int read = libusb_control_transfer(handle, 0xc0, 0x05, 0x00fc, 0,
                                                 &chip_id, 1, 1000);
        printf("USB 0bda:c820, Wi-Fi interface %d, chip-id read=%d value=0x%02x\n",
               interface_number, read, chip_id);
        fflush(stdout);
        if (read != 1 || chip_id != 0x09) throw std::runtime_error("RTL8821C chip identity not confirmed; no radio initialization performed");
        if (identity) return 0;
        WiFiDriver driver(logger);
        auto radio = driver.CreateRadio(handle, context, lock);
        if (!radio) throw std::runtime_error("Driver factory rejected this chip");
        session.adopt_device(std::move(radio));
        IRadio* device = session.device();
        SelectedChannel selected{};
        selected.Channel = static_cast<uint8_t>(channel);
        selected.ChannelWidth = CHANNEL_WIDTH_20;
        device->InitWrite(selected);
        std::atomic<unsigned> frames{0}, awdl{0};
        std::exception_ptr failure;
        g_devourer_should_stop = false;
        std::thread receiver([&] {
            try {
                device->StartRxLoop([&](const Packet& packet) {
                    if (packet.RxAtrib.pkt_rpt_type != RX_PACKET_TYPE::NORMAL_RX || packet.RxAtrib.crc_err) return;
                    ++frames;
                    const auto& data = packet.Data;
                    if (data.size() >= 32 && (data[0] & 0xfc) == 0xd0 && data[24] == 127 &&
                        data[25] == 0 && data[26] == 0x17 && data[27] == 0xf2 && data[28] == 8) ++awdl;
                });
            } catch (...) { failure = std::current_exception(); }
        });
        for (int second = 0; second < seconds; ++second) {
            std::this_thread::sleep_for(std::chrono::seconds(1));
            printf("channel=%d seconds=%d valid_frames=%u awdl_frames=%u\n",
                   channel, second + 1, frames.load(), awdl.load());
            fflush(stdout);
        }
        g_devourer_should_stop = true;
        device->StopRxLoop();
        receiver.join();
        device->Stop();
        if (failure) std::rethrow_exception(failure);
        return frames ? 0 : 3;
    } catch (const std::exception& error) {
        fprintf(stderr, "Probe failed: %s\n", error.what());
        return 1;
    }
}
