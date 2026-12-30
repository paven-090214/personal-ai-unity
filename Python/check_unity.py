"""실제로 Play 중인 Unity의 케이와 연결을 확인한다. 케이가 방 안을 1~3분 움직인다. 실행: python Python/check_unity.py

사물의 이름을 정해 두지 않고, 상태에서 지금 할 수 있는 것을 골라 시킨다. 문제가 있으면 멈추고 이유를 알려 준다.
"""
import argparse
import sys
import time

import kei_body


def check(right, text):
    print(("  좋음  " if right else "  문제  ") + text)
    if not right:
        raise SystemExit(1)


# 지금 그 행동을 할 수 있는 사물의 번호들
def options(state, type):
    return [item["object_id"] for item in state["objects"]
            if any(one["type"] == type and one["possible"] for one in item["affordances"])]


def find(state, object_id):
    return next(item for item in state["objects"] if item["object_id"] == object_id)


# 시키고, 접수된 답과 결과가 상태에 적힌 것과 같은지 봄
def do(body, type, target=None):
    start = time.monotonic()
    action = body.do(type, target)
    print(f"  {type} {target or ''}: {action['status']} {action['reason'] or ''} ({time.monotonic() - start:.1f}초)")
    check(action["status"] == "succeeded", f"{type}이(가) 끝까지 됨")
    state = body.state()
    check(any(one["action_id"] == action["action_id"] and one["status"] == "succeeded" for one in state["ended_actions"]), "상태에도 같은 결과가 있음")
    return state


def main():
    sys.stdout.reconfigure(encoding="utf-8")
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--port", type=int, default=kei_body.PORT)
    port = parser.parse_args().port
    body = kei_body.Body(port)
    state = body.state()
    # Play를 누르면 처음에 스스로 걸어감
    for _ in range(40):
        if not state["character"]["moving"]:
            break
        time.sleep(0.5)
        state = body.state()
    print(kei_body.describe(state))
    kei = state["character"]
    if kei["busy"] or kei["moving"] or kei["posture"] != "standing" or kei["holding_id"]:
        print("케이가 빈손으로 가만히 서 있을 때 다시 하기")
        return 2

    print("\n[거절] 할 수 없는 것은 시작하지 않고 이유를 알려 줌")
    check(body.act("stand")["reason"] == "NotSitting", "서 있는데 일어나라고 함")
    check(body.act("approach", "없는 물건")["reason"] == "UnknownObject", "없는 물건")
    check(body.act("날기")["reason"] == "UnknownAction", "없는 행동")

    print("\n[두 번 보내기] 같은 번호는 한 번만 함")
    goal = max(options(state, "approach"), key=lambda name: find(state, name)["distance"] if find(state, name)["kind"] != "object" else 0)
    first = body.act("approach", goal, action_id="check-1-" + body.session)
    again = body.act("approach", goal, action_id=first["action_id"])
    check(first["status"] == again["status"] == "running", "두 번째는 하고 있는 것을 알려 줌")
    check(body.act("stand", action_id=first["action_id"])["reason"] == "RepeatedAction", "같은 번호로 다른 행동은 안 됨")
    check(body.act("sit", (options(state, "sit") or ["-"])[0])["reason"] == "Busy", "하는 중에는 다른 행동이 안 됨")

    print("\n[연결 끊김] 가는 도중에 끊고 새로 연결함")
    time.sleep(1)
    body.close()
    time.sleep(1)
    other = kei_body.Body(port)  # Python을 껐다 켠 것처럼 처음부터
    other.state()
    check(other.result(first["action_id"])["status"] == "running", "끊긴 동안에도 케이는 가고 있음")
    check(other.wait(first["action_id"])["status"] == "succeeded", "새 연결에서 결과를 받음")
    other.close()

    print("\n[그만두기]")
    away = next(name for name in options(body.state(), "approach") if name != goal)
    action = body.act("approach", away)
    try:
        body.wait(action["action_id"], timeout=0.3)
        check(False, "아직 가는 중이어야 함")
    except kei_body.StillRunning:
        check(True, "기다리는 시간이 끝나도 행동은 계속됨")
    check(body.cancel(action["action_id"]), "멈추라고 함")
    check(body.wait(action["action_id"])["status"] == "cancelled", "멈춘 뒤 취소로 끝남")

    print("\n[이어서 하기]")
    state = body.state()
    seats = options(state, "sit")
    if seats:
        state = do(body, "sit", seats[0])
        check(state["character"]["seat_id"] == seats[0] and find(state, seats[0])["state"] == "occupied", "앉은 곳이 상태와 같음")
        state = do(body, "stand")
        check(state["character"]["posture"] == "standing", "일어남")
    items = options(state, "pick_up")
    if items:
        state = do(body, "pick_up", items[0])
        check(state["character"]["holding_id"] == items[0], "든 것이 상태와 같음")
        # 놓을 자리가 좁으면 안 될 수도 있으므로, 될 때까지 다른 곳에 놓아 봄
        for place in options(state, "place"):
            action = body.do("place", place)
            print(f"  place {place}: {action['status']} {action['reason'] or ''}")
            if action["status"] == "succeeded":
                break
        state = body.state()
        check(state["character"]["holding_id"] is None and find(state, items[0])["place_id"] == place, "놓은 곳이 상태와 같음")

    times = []
    for _ in range(200):
        start = time.perf_counter()
        body.state()
        times.append(time.perf_counter() - start)
    times.sort()
    print(f"\n상태를 묻는 데 걸린 시간: 보통 {times[100] * 1000:.0f}ms, 가장 길 때 {times[-1] * 1000:.0f}ms")
    body.close()
    print("모두 좋음")
    return 0


if __name__ == "__main__":
    try:
        raise SystemExit(main())
    except OSError as error:
        print(error, file=sys.stderr)
        raise SystemExit(2)
