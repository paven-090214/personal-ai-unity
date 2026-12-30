"""Unity 없이 가짜 Unity로 연결 코드를 시험한다. 실행: python -m unittest discover Python/tests"""
import json
import socket
import sys
import threading
import unittest
from pathlib import Path

sys.path.insert(0, str(Path(__file__).parents[1]))
import kei_body  # noqa: E402


# 진짜 Unity처럼 한 줄씩 받고 답함. 정해 둔 차례(troubles)에는 답을 보내지 않거나 끊음
class FakeUnity:
    def __init__(self, port=0):
        self.session = "first"
        self.actions = {}
        self.begun = []      # 실제로 시작한 행동. 두 번 시작하면 두 번 들어감
        self.requests = []
        self.troubles = []   # "cut": 처리한 뒤 답하기 전에 끊음, "silent": 답하지 않음, "junk": JSON이 아닌 답, "other": 다른 요청의 답
        self.connections = []
        self.listener = socket.create_server(("127.0.0.1", port))
        self.port = self.listener.getsockname()[1]
        threading.Thread(target=self.accept, daemon=True).start()

    def accept(self):
        while True:
            try:
                connection, _ = self.listener.accept()
            except OSError:
                return
            self.connections.append(connection)
            threading.Thread(target=self.serve, args=(connection,), daemon=True).start()

    def serve(self, connection):
        try:
            for line in connection.makefile("rb"):
                request = json.loads(line)
                self.requests.append(request)
                answer = json.dumps(self.answer(request), ensure_ascii=False).encode()
                trouble = self.troubles.pop(0) if self.troubles else None
                if trouble == "cut":
                    connection.shutdown(socket.SHUT_RDWR)
                    return
                if trouble == "silent":
                    continue
                if trouble == "junk":
                    answer = b"HTTP/1.1 400 Bad Request"
                if trouble == "other":
                    answer = json.dumps({"request_id": "x", "ok": True, "session_id": "first", "state": {}}).encode()
                connection.sendall(answer[:3])  # 한 줄이 나뉘어 와도 됨
                connection.sendall(answer[3:] + b"\n")
        except OSError:
            pass

    def answer(self, request):
        answer = {"request_id": request["request_id"], "session_id": self.session, "ok": True}
        if request["op"] == "state":
            return answer | {"state": {"revision": 1}}
        if request["session_id"] != self.session:
            return answer | {"ok": False, "error": "WrongSession"}
        name = request["action_id"]
        if request["op"] == "act" and name not in self.actions:
            action = {"action_id": name, "type": request["type"], "target_id": request["target_id"], "status": "running", "reason": None}
            if request["target_id"] == "taken":
                return answer | {"action": action | {"status": "rejected", "reason": "SeatTaken"}}
            self.begun.append(name)
            self.actions[name] = action
        if name not in self.actions:
            return answer | {"ok": False, "error": "UnknownActionId"}
        if request["op"] == "cancel":
            self.actions[name]["status"] = "cancelled"
            return answer | {"cancelling": True, "action": self.actions[name]}
        return answer | {"action": self.actions[name]}

    def close(self):
        self.listener.close()
        for connection in self.connections:
            try:
                connection.shutdown(socket.SHUT_RDWR)
            except OSError:
                pass  # 이미 끊어짐


class BodyTests(unittest.TestCase):
    def setUp(self):
        self.unity = FakeUnity()
        self.body = kei_body.Body(self.unity.port, timeout=0.5)
        self.addCleanup(self.unity.close)
        self.addCleanup(self.body.close)

    def test_asks_and_waits_for_the_result(self):
        action = self.body.act("type", "computer_1", keys=30)
        self.assertEqual("running", action["status"])
        self.assertEqual({"keys": 30}, self.unity.requests[-1]["parameters"])
        threading.Timer(0.2, lambda: self.unity.actions[action["action_id"]].update(status="failed", reason="ComputerGone")).start()
        self.assertEqual("ComputerGone", self.body.wait(action["action_id"], every=0.02)["reason"])
        self.assertEqual(1, len(self.unity.connections))

    def test_a_rejected_action_is_not_waited_for(self):
        self.assertEqual("SeatTaken", self.body.do("sit", "taken")["reason"])
        self.assertEqual([], self.unity.begun)

    # Unity는 받았는데 대답이 오다 끊긴 경우. 같은 번호로 다시 물으므로 한 번만 함
    def test_does_it_once_when_the_answer_is_lost(self):
        self.body.state()
        self.unity.troubles = ["cut"]
        action = self.body.act("sit", "sofa")
        self.assertEqual("running", action["status"])
        self.assertEqual([action["action_id"]], self.unity.begun)
        self.assertEqual(2, len(self.unity.connections))

    def test_gives_up_when_it_is_cut_again(self):
        self.body.state()
        self.unity.troubles = ["cut", "cut"]
        with self.assertRaises(kei_body.NotConnected) as lost:
            self.body.do("sit", "sofa")
        # 다음에 물으면 어떻게 됐는지 알 수 있음
        self.assertEqual("running", self.body.result(lost.exception.action_id)["status"])

    def test_no_answer_is_not_a_failure_of_the_action(self):
        self.body.state()
        self.unity.troubles = ["silent"]
        with self.assertRaises(kei_body.NotConnected):
            self.body.act("sit", "sofa", action_id="a")
        self.assertEqual(["a"], self.unity.begun)
        self.assertEqual("running", self.body.act("sit", "sofa", action_id="a")["status"])
        self.assertEqual(["a"], self.unity.begun)

    def test_something_else_on_the_port(self):
        for trouble in ("junk", "other"):
            self.body.close()
            self.unity.troubles = [trouble, trouble]
            with self.assertRaises(kei_body.NotConnected):
                self.body.state()

    def test_unity_was_started_again(self):
        action = self.body.act("sit", "sofa")
        port = self.unity.port
        self.unity.close()
        with self.assertRaises(kei_body.NotConnected):
            self.body.result(action["action_id"])
        self.unity = FakeUnity(port)
        self.unity.session = "second"
        self.addCleanup(self.unity.close)
        with self.assertRaises(kei_body.Restarted):
            self.body.act("stand")
        self.assertEqual([], self.unity.begun)
        self.body.state()
        self.assertEqual("running", self.body.act("stand")["status"])
        with self.assertRaises(kei_body.Refused):
            self.body.result(action["action_id"])

    def test_nobody_is_there(self):
        self.unity.close()
        with self.assertRaises(OSError):  # life.py가 잡는 오류
            self.body.state()

    def test_waiting_ends_and_the_action_goes_on(self):
        action = self.body.act("sit", "sofa")
        with self.assertRaises(kei_body.StillRunning) as late:
            self.body.wait(action["action_id"], timeout=0.1, every=0.02)
        self.assertEqual("running", late.exception.action["status"])
        self.assertTrue(self.body.cancel(action["action_id"]))
        self.assertEqual("cancelled", self.body.wait(action["action_id"])["status"])

    def test_describes_what_can_be_done(self):
        can = [{"type": "look_at", "possible": True}, {"type": "pick_up", "possible": False, "reason": "HandsFull"}]
        kei = {"posture": "standing", "moving": False, "action": None, "seat_id": None, "holding_id": "book", "reading_id": None, "using_id": None, "look_target_id": None, "affordances": []}
        text = kei_body.describe({"character": kei, "objects": [
            {"object_id": "book", "label": "책", "distance": 0, "place_id": None, "affordances": []},
            {"object_id": "cup", "label": "컵", "distance": 1.24, "place_id": "desk", "affordances": can}, {"object_id": "desk", "label": None, "distance": 1, "affordances": []}]})
        self.assertIn("든 것: 책", text)
        self.assertIn("컵 [cup] 1.2m, 놓인 곳: desk: look_at", text)
        self.assertNotIn("pick_up", text)


if __name__ == "__main__":
    unittest.main()
