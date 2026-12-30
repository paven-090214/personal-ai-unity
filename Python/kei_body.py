"""Unity에 있는 케이의 몸에 상태를 묻고 행동을 요청한다. 표준 라이브러리만 쓴다.

    body = Body()
    state = body.state()                         # 방과 케이의 상태, 지금 할 수 있는 행동
    action = body.do("sit", "sofa_2_left")       # 요청하고 끝날 때까지 기다림
    action["status"], action["reason"]           # "succeeded", None

Unity와의 약속은 docs/design.md 5.2에 있다. 직접 해 보기: python Python/kei_body.py state
"""
import json
import socket
import time
import uuid

HOST = "127.0.0.1"  # 이 PC 안에서만 연결됨
PORT = 47321        # Unity의 AgentLink와 같아야 함
VERSION = 1


# 아래 오류는 모두 OSError라서, life.py의 ERRORS처럼 OSError를 잡는 곳에서 함께 잡힘
class NotConnected(ConnectionError):
    """Unity에 연결할 수 없거나 대답이 없음. 방금 요청한 행동이 시작됐는지는 모름.
    action_id: 그 행동의 번호. 다시 연결되면 result나 wait로 어떻게 됐는지 확인함."""

    def __init__(self, text, action_id=None):
        super().__init__(text)
        self.action_id = action_id


class Restarted(NotConnected):
    """Unity가 다시 시작됨. 그 전의 행동과 상태는 없어졌으므로 state()부터 다시 해야 함."""


class StillRunning(TimeoutError):
    """기다리는 시간 안에 행동이 끝나지 않음. 실패가 아니고, 케이는 계속하고 있음. action: 마지막으로 본 모습."""

    def __init__(self, action):
        super().__init__(f"{action['type']}이(가) 아직 끝나지 않음 ({action['action_id']})")
        self.action = action


class Refused(ValueError):
    """Unity가 이 질문을 이해하지 못함. 행동이 거절된 것과는 다름(그때는 status가 "rejected")."""


class Body:
    # timeout: 대답 하나를 기다리는 시간(초). 행동이 끝나는 데 걸리는 시간이 아님
    def __init__(self, port=PORT, timeout=5.0):
        self.port = port
        self.timeout = timeout
        self.session = None  # Unity가 켜질 때마다 바뀌는 번호. 첫 대답에서 받아 둠
        self._socket = None
        self._unread = b""

    # --- 케이에게 묻고 시키기 ---

    def state(self):
        """방과 케이의 상태를 딕셔너리로 돌려줌. 여기 적힌 행동 이름과 object_id를 act에 그대로 씀."""
        answer = self._ask({"op": "state"})
        self.session = answer["session_id"]  # Unity가 다시 시작됐어도 여기서부터 새로 이어 감
        return answer["state"]

    def act(self, type, target=None, action_id=None, **parameters):
        """행동을 요청하고 바로 돌아옴. status가 "running"이면 시작한 것, "rejected"면 reason 때문에 시작하지 않은 것."""
        # 번호를 여기서 정해 두므로, 대답을 못 받아 다시 보내도 케이가 두 번 하지 않음
        request = {"op": "act", "action_id": action_id or uuid.uuid4().hex, "type": type, "target_id": target}
        if parameters:
            request["parameters"] = parameters
        return self._ask(request)["action"]

    def result(self, action_id):
        """요청했던 행동이 지금 어떻게 됐는지. 이룬 것이 나중에 깨졌으면 "over"에 이유가 있음(앉은 의자가 없어짐 등)."""
        return self._ask({"op": "result", "action_id": action_id})["action"]

    def cancel(self, action_id):
        """그만두게 함. 앉는 중처럼 멈출 수 없으면 False. True여도 끝날 때까지 wait로 기다려야 다음 행동을 할 수 있음."""
        return self._ask({"op": "cancel", "action_id": action_id}).get("cancelling", False)

    def wait(self, action_id, timeout=120.0, every=0.1):
        """끝날 때까지 기다려 결과를 돌려줌. 시간이 지나면 StillRunning."""
        end = time.monotonic() + timeout
        while True:
            action = self.result(action_id)
            if action["status"] != "running":
                return action
            if time.monotonic() >= end:
                raise StillRunning(action)
            time.sleep(every)

    def do(self, type, target=None, timeout=120.0, **parameters):
        """act와 wait를 한 번에. 거절되면 기다리지 않고 돌려줌."""
        action = self.act(type, target, **parameters)
        return action if action["status"] == "rejected" else self.wait(action["action_id"], timeout)

    def close(self):
        if self._socket:
            self._socket.close()
        self._socket = None
        self._unread = b""

    def __enter__(self):
        return self

    def __exit__(self, *_):
        self.close()

    # --- 연결 ---

    # 연결이 끊어졌으면 새로 연결해 한 번 더 보냄. 모든 요청이 두 번 보내도 괜찮게 되어 있음
    def _ask(self, request):
        if request["op"] != "state":
            if self.session is None:
                self.state()
            request["session_id"] = self.session
        request |= {"schema_version": VERSION, "request_id": uuid.uuid4().hex}
        line = json.dumps(request, ensure_ascii=False).encode() + b"\n"
        for last in (False, True):
            try:
                answer = self._exchange(line, request["request_id"])
                break
            except (OSError, ValueError) as error:  # ValueError: 대답이 JSON이 아님 (다른 프로그램의 포트)
                self.close()  # 늦게 온 대답이 다음 질문의 대답으로 읽히지 않게 함
                # 시간 초과(멈춰 있음)와 거부(꺼져 있음)는 바로 다시 해도 같음
                if last or isinstance(error, (TimeoutError, ConnectionRefusedError)):
                    raise NotConnected(f"Unity가 대답하지 않음: {error}", request.get("action_id")) from error
        if answer["ok"]:
            return answer
        if answer["error"] == "WrongSession":
            self.session = None
            raise Restarted("Unity가 다시 시작됨. state()부터 다시 하기", request.get("action_id"))
        raise Refused(answer["error"])

    def _exchange(self, line, request_id):
        end = time.monotonic() + self.timeout
        if self._socket is None:
            self._socket = socket.create_connection((HOST, self.port), self.timeout)
        self._socket.settimeout(self.timeout)
        self._socket.sendall(line)
        while b"\n" not in self._unread:
            self._socket.settimeout(max(0.001, end - time.monotonic()))
            part = self._socket.recv(65536)
            if not part:
                raise ConnectionResetError("연결이 끊어짐")
            self._unread += part
        text, self._unread = self._unread.split(b"\n", 1)
        answer = json.loads(text)
        if not isinstance(answer, dict) or answer.get("request_id") != request_id:
            raise ValueError("다른 요청의 대답")
        return answer


# LLM에게 보여 줄 짧은 글. 좌표는 빼고, 지금 할 수 있는 행동만 적음
def describe(state):
    names = {item["object_id"]: item["label"] or item["object_id"] for item in state["objects"]}
    kei = state["character"]

    def can(affordances):
        return ", ".join(one["type"] for one in affordances if one["possible"]) or "없음"

    lines = [f"케이: {'앉아 있음' if kei['posture'] == 'sitting' else '걷는 중' if kei['moving'] else '서 있음'}"]
    for key, text in (("seat_id", "앉은 곳"), ("holding_id", "든 것"), ("reading_id", "읽는 책"), ("using_id", "쓰는 컴퓨터"), ("look_target_id", "보는 것")):
        if kei[key]:
            lines.append(f"  {text}: {names.get(kei[key], kei[key])}")
    if kei["action"]:
        lines.append(f"  하는 중: {kei['action']['type']}")
    lines.append(f"  할 수 있는 것: {can(kei['affordances'])}")
    for item in state["objects"]:
        where = f", 놓인 곳: {names.get(item['place_id'], item['place_id'])}" if item.get("place_id") else ""
        lines.append(f"{names[item['object_id']]} [{item['object_id']}] {item['distance']:.1f}m{where}: {can(item['affordances'])}")
    return "\n".join(lines)


def main():
    import argparse
    import sys

    sys.stdout.reconfigure(encoding="utf-8")
    parser = argparse.ArgumentParser(description="Unity에서 Play 중인 케이에게 물어보거나 시킨다.")
    parser.add_argument("what", help="state, 또는 행동 이름 (approach, sit, stand, pick_up, place, look_at, read, type ...)")
    parser.add_argument("target", nargs="?", help="사물의 object_id. state에 나옴")
    parser.add_argument("--keys", type=int, help="type일 때 칠 글쇠 수")
    parser.add_argument("--port", type=int, default=PORT)
    args = parser.parse_args()
    try:
        with Body(args.port) as body:
            if args.what == "state":
                print(describe(body.state()))
                return 0
            action = body.do(args.what, args.target, **({} if args.keys is None else {"keys": args.keys}))
            print(action["status"], action["reason"] or "")
            return 0 if action["status"] == "succeeded" else 1
    except (OSError, Refused) as error:
        print(error, file=sys.stderr)
        return 2


if __name__ == "__main__":
    raise SystemExit(main())
