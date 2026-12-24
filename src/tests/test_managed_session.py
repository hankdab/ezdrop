"""Managed receiver tests with no radio, network listener or real certificates."""
import io
from pathlib import Path
import sys
import threading
from types import SimpleNamespace
import unittest
from unittest.mock import Mock, patch

sys.path.insert(0, str(Path(__file__).resolve().parents[1] / 'airdrop'))
import announce
import service


class DesktopSessionTests(unittest.TestCase):
    def test_receiver_waits_for_desktop_eof_without_hourly_timer(self):
        args = SimpleNamespace(address='fe80::1', ifindex=1, name='Test', model=service.MODEL,
                               ui_consent=True, sid='001122334455', seconds=0)
        done = threading.Event()
        server = Mock()
        server.shutdown.side_effect = done.set
        server.serve_forever.side_effect = lambda: self.assertTrue(done.wait(3))
        with (patch('service.certificate', return_value=('test', 'test')),
              patch('service.ssl.SSLContext'), patch('service.make_server', return_value=server),
              patch('zeroconf.Zeroconf') as zc, patch('zeroconf.ServiceInfo'),
              patch('service.threading.Timer') as timer, patch('service.sys.stdin', io.StringIO(''))):
            service.serve_locked(args, Path('unused'))
        timer.assert_not_called()
        server.shutdown.assert_called_once()
        server.server_close.assert_called_once()
        zc.return_value.unregister_service.assert_called_once()

    def test_announcer_continues_after_clock_jump_and_stops_on_eof(self):
        done = threading.Event()
        def read(_):
            if not done.wait(3):
                return b'timeout'
            return b''
        desktop = SimpleNamespace(buffer=SimpleNamespace(read=read))
        with (patch('announce.socket.socket') as sock, patch('announce.sys.stdin', desktop),
              patch('announce.time', SimpleNamespace(monotonic=Mock(side_effect=[0, 7200, 7201])))):
            sender = sock.return_value.__enter__.return_value.sendto
            def sent(*args):
                if sender.call_count >= 2: done.set()
            sender.side_effect = sent
            try:
                announce.announce('fe80::1', 1, '001122334455', 0)
            finally:
                done.set()
            self.assertGreaterEqual(sender.call_count, 2)
