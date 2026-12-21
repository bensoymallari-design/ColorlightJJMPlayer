import unittest

from jjmplayer import protocol


class ProtocolTests(unittest.TestCase):
    def test_brightness_frame_layout(self):
        frame = protocol.brightness_frame(40)
        self.assertEqual(len(frame), 77)
        self.assertEqual(frame[0:6], protocol.DST_MAC)
        self.assertEqual(frame[6:12], protocol.SRC_MAC)
        self.assertEqual(frame[12], 0x0A)
        self.assertEqual(frame[13:17], bytes((40, 40, 40, 0xFF)))

    def test_sync_frame_layout(self):
        frame = protocol.sync_frame(200)
        self.assertEqual(len(frame), 112)
        self.assertEqual(frame[12], 0x01)
        self.assertEqual(frame[13], 0x07)
        self.assertEqual(frame[35], 200)
        self.assertEqual(frame[36], 0x05)
        self.assertEqual(frame[38:41], bytes((200, 200, 200)))

    def test_discover_sets_card_index(self):
        frame = protocol.discover_frame(3)
        self.assertEqual(len(frame), 284)
        self.assertEqual(frame[12], 0x07)
        self.assertEqual(frame[16], 3)

    def test_pixel_row_splits_and_orders_color(self):
        pixels = bytes((10, 20, 30)) * 500
        frames = protocol.pixel_frames(4, pixels, "BGR")
        self.assertEqual(len(frames), 2)
        first = frames[0]
        self.assertEqual(first[12], 0x55)
        self.assertEqual(first[13:21], bytes((0, 4, 0, 0, 0x01, 0xF1, 0x08, 0x88)))
        self.assertEqual(first[21:24], bytes((30, 20, 10)))
        second = frames[1]
        self.assertEqual(second[17:19], bytes((0, 3)))
        self.assertEqual(len(second), 60)

    def test_parse_discovery_response(self):
        frame = bytearray(1070)
        frame[0:6] = b"\xff" * 6
        frame[6:12] = protocol.DST_MAC
        frame[12] = 0x08
        frame[13] = 0x05
        frame[15] = 10
        frame[16] = 16
        frame[13 + 21] = 0
        frame[13 + 22] = 128
        frame[13 + 23] = 0
        frame[13 + 24] = 64
        frame[13 + 85] = 2
        info = protocol.parse_response(bytes(frame), 0)
        self.assertIsNotNone(info)
        self.assertEqual(info.index, 2)
        self.assertEqual(info.width, 128)
        self.assertEqual(info.height, 64)
        self.assertEqual(info.firmware, "10.16")


if __name__ == "__main__":
    unittest.main()
