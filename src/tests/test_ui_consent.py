"""Desktop consent channel: only a matching explicit yes accepts; silence declines."""
import contextlib
from email.message import Message
import io
import json
from pathlib import Path
import plistlib
import sys
import tempfile
import threading
import unittest
from unittest.mock import Mock, patch

sys.path.insert(0, str(Path(__file__).resolve().parents[1] / 'airdrop'))
import service
from protocol import encode_dvzip


class UiConsentTest(unittest.TestCase):
    def ask(self, answer_for, timeout=2):
        out = io.StringIO()
        def respond():
            for _ in range(200):
                lines = out.getvalue().splitlines()
                if lines:
                    event = json.loads(lines[0])
                    for answer in answer_for(event):
                        service._answers.put(answer)
                    return
                threading.Event().wait(0.01)
        threading.Thread(target=respond, daemon=True).start()
        with contextlib.redirect_stdout(out):
            result = service.ui_confirm("Phone", [{'FileName': 'a.png', 'FileSize': 5}], timeout)
        return result, [json.loads(line) for line in out.getvalue().splitlines()]

    def test_matching_yes_accepts(self):
        result, events = self.ask(lambda e: [{'id': 'stale', 'accept': True}, {'id': e['id'], 'accept': True}])
        self.assertTrue(result)
        self.assertEqual(events[0]['files'], ['a.png'])
        self.assertEqual(events[0]['bytes'], 5)
        self.assertEqual(events[0]['kind'], 'unknown')

    def test_sender_icon_uses_only_model_and_does_not_grant_consent(self):
        for model, expected in [('iPhone17,1', 'phone'), ('iPod9,1', 'phone'), ('iPad15,4', 'tablet'),
                                ('MacBookAir10,1', 'laptop'), ('iMac21,1', 'desktop'), ('Macmini9,1', 'desktop'),
                                ('Other', 'unknown'), (None, 'unknown'), ([], 'unknown')]:
            with self.subTest(model=model):
                out = io.StringIO()
                with contextlib.redirect_stdout(out):
                    accepted = service.ui_confirm('My iPhone', [{'FileName': 'a.png'}], timeout=0,
                                                  kind=service.device_kind(model))
                self.assertFalse(accepted)
                self.assertEqual(json.loads(out.getvalue().splitlines()[0])['kind'], expected)

    def test_decline_and_timeout(self):
        self.assertFalse(self.ask(lambda e: [{'id': e['id'], 'accept': 'yes'}])[0])
        result, events = self.ask(lambda e: [], timeout=0.3)
        self.assertFalse(result)
        self.assertEqual(events[-1]['event'], 'ask-expired')

    def test_name_and_model_validation(self):
        self.assertEqual(service.display_name('  My PC\n'), 'My PC')
        for bad in ('', 'x' * 41):
            with self.assertRaises(Exception):
                service.display_name(bad)
        self.assertEqual(service.model_name('iMac21,1'), 'iMac21,1')
        with self.assertRaises(Exception):
            service.model_name('../evil')


class DesktopTransferTest(unittest.TestCase):
    """Exercise the request handler, with in-memory HTTP streams and a simulated user."""

    def setUp(self):
        self.dest = Path(self.enterContext(tempfile.TemporaryDirectory()))
        self.out = self.enterContext(contextlib.redirect_stdout(io.StringIO()))
        with patch.object(service.ThreadingHTTPServer, 'server_bind'), patch.object(service.ThreadingHTTPServer, 'server_activate'):
            self.server = self.enterContext(service.make_server(('::1', 0), 0, self.dest, service.ui_confirm))
        self.handler = self.connection()
        self.accept = True
        answers = self.enterContext(patch.object(service, '_answers'))
        answers.get.side_effect = lambda timeout: {'id': self.events('ask')[-1]['id'], 'accept': self.accept}

    def connection(self):
        handler = object.__new__(self.server.RequestHandlerClass)
        handler.client_address = ('::1', 1234)
        handler.wfile = io.BytesIO()
        handler.watchdog = Mock()
        handler.answer = Mock()
        self.addCleanup(lambda: handler.watchdog.cancel())
        return handler

    def events(self, *kinds):
        records = (json.loads(line) for line in self.out.getvalue().splitlines() if line.startswith('{'))
        return [event for event in records if event.get('event') in kinds]

    def post(self, path, body, handler=None):
        handler = handler or self.handler
        handler.path = path
        handler.headers = Message()
        handler.headers['Content-Length'] = str(len(body))
        handler.rfile = io.BytesIO(body)
        handler.do_POST()
        return handler.answer.call_args.args[0]

    def ask(self):
        body = plistlib.dumps({'SenderComputerName': 'Phone', 'TransferID': {'id': 'peer-id'},
                               'Files': [{'FileName': 'note.txt', 'FileSize': 2}]})
        self.assertEqual(self.post('/Ask', body), 200 if self.accept else 403)
        return self.events('ask')[-1]['id']

    def test_unrelated_connection_does_not_interrupt_approved_upload(self):
        ask_id = self.ask()
        self.assertNotEqual(ask_id, 'peer-id')
        other = self.connection()
        self.assertEqual(self.post('/Discover', b'invalid metadata', other), 400)
        other.finish()
        self.assertEqual(self.post('/Upload', encode_dvzip([('note.txt', b'ok')])), 200)
        self.handler.finish()
        self.assertEqual({event['id'] for event in self.events('progress')}, {ask_id})
        saved, = self.events('transfer-saved', 'transfer-failed')
        self.assertEqual(saved['id'], ask_id)
        self.assertEqual((Path(saved['path']) / 'note.txt').read_bytes(), b'ok')
        self.assertIn('Saved transfer to ', self.out.getvalue())

    def test_decline_never_starts_a_transfer(self):
        self.accept = False
        self.ask()
        self.assertEqual(self.post('/Upload', encode_dvzip([('note.txt', b'ok')])), 403)
        self.handler.finish()
        self.assertEqual(self.events('progress', 'transfer-saved', 'transfer-failed'), [])

    def test_malformed_upload_fails_once(self):
        ask_id = self.ask()
        self.assertEqual(self.post('/Upload', encode_dvzip([('different.txt', b'ok')])), 400)
        self.handler.finish()
        self.assertEqual(self.events('transfer-saved', 'transfer-failed'),
                         [{'event': 'transfer-failed', 'id': ask_id, 'code': 'malformed'}])

    def test_save_failure_emits_one_terminal_event(self):
        ask_id = self.ask()
        with patch('streaming.receive', side_effect=OSError()):
            self.assertEqual(self.post('/Upload', encode_dvzip([('note.txt', b'ok')])), 500)
        self.handler.finish()
        self.assertEqual(self.events('transfer-saved', 'transfer-failed'),
                         [{'event': 'transfer-failed', 'id': ask_id, 'code': 'save_failed'}])

    def test_disconnect_before_upload_is_correlated(self):
        ask_id = self.ask()
        self.handler.finish()
        self.assertEqual(self.events('transfer-saved', 'transfer-failed'),
                         [{'event': 'transfer-failed', 'id': ask_id, 'code': 'connection'}])

    def test_replaced_approval_cannot_reuse_local_id(self):
        first = self.ask()
        second = self.ask()
        self.assertNotEqual(first, second)
        self.assertEqual(self.post('/Upload', encode_dvzip([('note.txt', b'ok')])), 200)
        self.handler.finish()
        self.assertEqual([(event['event'], event['id']) for event in self.events('transfer-failed', 'transfer-saved')],
                         [('transfer-failed', first), ('transfer-saved', second)])

    def test_broken_reply_after_save_cannot_turn_success_into_failure(self):
        ask_id = self.ask()
        self.handler.answer.side_effect = BrokenPipeError()
        self.post('/Upload', encode_dvzip([('note.txt', b'ok')]))
        self.handler.finish()
        saved, = self.events('transfer-saved', 'transfer-failed')
        self.assertEqual((saved['event'], saved['id']), ('transfer-saved', ask_id))


if __name__ == '__main__':
    unittest.main()
