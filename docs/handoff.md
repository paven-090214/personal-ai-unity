# 인계: 회전·출발·정지와 배치 영역

> **진행 상태 (2026-12-29):** P0-1의 다리 겹침과 벌림까지 고쳤고 사용자가 영상을 보고 승인했다. 결과는 [done.md](done.md), 방식은 [design.md의 이동과 애니메이션](design.md#이동과-애니메이션)에 있다. 팔·허리·무릎(P0-3의 앞부분)도 2026-12-29에 승인받았다. 영역 배치와 물건 위치 조회도 구현했고, 그때 다시 생긴 제자리 회전과 멈춤을 집기·놓기에서 없앴다. 이것도 2026-12-29에 영상으로 승인받았다. 이어서 책 읽기를 구현했고([design.md 5.9](design.md#59-앉아서-책-읽기)) 2026-12-30에 영상으로 승인받았다. 2026-12-30에 `733a90a` 검토에서 나온 상태 처리 결함을 고쳤고, 이어서 책상 앞 의자와 컴퓨터 사용을 구현했다([design.md 5.10](design.md#510-컴퓨터-사용)). 이것은 2026-12-30에 승인받았다. 이어서 환경 상태 조회를 구현했다([design.md 4.2](design.md#42-상태-조회)). 같은 날 Python 연결과 `approach`도 구현했다([design.md 6](design.md#6-통신-및-실행-환경)). `approach`의 영상 승인과 `life.py` 연결이 남았다.
>
> **지금도 유효한 것은 2절(사용자가 정한 조건), 5절(도구와 백업), 6절(작업 규칙)이다.** 1·3·4절과 아래 두 검토 의견은 끝난 일의 기록이다.
>
> **지난 검토에서 나온 의견:** 다리가 서로 통과함(40초, 44초), 발을 지나치게 벌림(13초, 54초), 놓을 때 팔이 로봇 같음, 팔만으로 될 때도 허리와 무릎을 씀, 제자리 회전 코드가 남아 있음, 시험이 실제 모델을 쓰지 않음. 모두 고쳤고 승인받았다.
>
> **`320baf1`에 대한 검토 의견과 결과 (2026-12-29):** 자세히는 [done.md](done.md)에 있다.
>
> | 의견 | 확인 | 결과 |
> |---|---|---|
> | P0 자세와 걷는 길을 따로 검사함 | 맞음 | 후보 자리마다 미리 걸어 보고 함께 비교한다 |
> | P0 후보를 비교할 때 일부 비용이 빠짐 | 맞음 | 비용 하나로 비교한다 |
> | P0 손가락을 펴는 동안 자리를 다시 보지 않음 | 맞음 | 계속 확인하고, 막히면 다시 쥔다 |
> | P1 컵 손잡이를 크기에 넣지 않음 | 맞음 | 넣었다 |
> | P1 한 프레임에 모두 계산함 | 맞음 | 여러 프레임에 나눴다. 그동안 서 있는다 |
> | 정강이와 컵이 가구에 닿음 | 맞음 | 다리 굵기와 든 물건의 흔들림까지 넣었다 |
> | 면이 겹치면 첫 번째 면만 답함 | 맞음 | 지금 씬에는 겹치는 면이 없어 남겨 두었다 |
> | 실제 Game 창의 성능 | 확인 못 함 | 미검증 |
>
> **다시 재는 방법:** `bash Private/Tools/halts.sh ArriveRepeatCheck_60 5`는 집기·놓기 50번을 돌려 멈춤, 제자리 회전, 다리 겹침, 생각한 시간을 보여 준다. 자동 시험은 `SheGetsThereInOneGoAndTouchesNothing`이다. 앉으러 갈 때의 멈춤은 `halts.sh ArriveMixedCheck_60 2`의 4번과 14번 동작에서 나온다.

2026-12-28에 작성했다. 이 작업이 끝나면 내용을 design.md, done.md로 옮기고 이 파일을 지운다. 시작 커밋은 `7f77f05` 다음의 이 문서 커밋이다.

## 1. 무엇을 하는가 (지난 기록)

집기와 내려놓기는 동작하지만 이동이 로봇처럼 보인다. 사용자가 다음 순서와 조건을 승인했다. 책 읽기는 이 순서가 모두 승인된 뒤에 하기로 했고, 2026-12-29에 모두 승인받았다.

| 단계 | 작업 |
|---|---|
| P0-1 | 커브턴, 출발, 정지를 끊기지 않는 하나의 동작으로 만든다 |
| P0-2 | 접근 위치와 방향을 출발 전에 정한다 |
| P0-3 | 놓을 자리를 점이 아니라 영역으로 다루고, 팔만으로 닿으면 팔만 쓴다 |
| P1 | 물건의 위치와 상태를 조회한다 |
| P2 | 손가락과 컵 손잡이의 겹침을 줄인다 |
| 다음 | 책 펼치기와 읽기 |

P0-1을 영상으로 승인받은 뒤 P0-3의 팔·허리·무릎, 영역 배치와 물건 위치, 책 읽기 순서로 간다. 단계마다 따로 커밋한다.

## 2. 사용자가 정한 조건

**회전과 이동**

| 지금 | 목표 |
|---|---|
| 회전 → 정지 → 출발 | 회전하면서 출발 |
| 이동 → 정지 → 방향 조정 → 집기 | 이동하면서 방향을 맞춘 뒤 집기 |
| 내려놓기 → 정지 → 회전 → 출발 | 내려놓은 뒤 방향을 바꾸며 출발 |

- 이동과 집기에서 제자리 회전은 0회다. 공간이 부족하면 제자리에서 도는 대신 다른 경로나 설 자리를 고른다. 충돌을 감수하고 억지로 돌지 않는다.
- 서서 뒤를 돌아볼 때도 기존 제자리걸음을 쓰지 않고 두세 걸음의 작은 커브턴을 쓴다.
- 제자리 회전은 마지막 수단으로도 남기지 않는다. 작은 곡선 → 다른 방향의 곡선 → 보폭과 걸음 수 조정 → 다른 경로나 설 자리 → 실패나 다른 행동 순서다.
- 두세 걸음을 우선하되 걸음 수를 맞추려고 무리한 자세를 만들지 않는다.
- 다리 충돌은 허벅지와 종아리까지 케이의 실제 두께로 본다.
- 특정 시험 경로에 맞춰 비용과 각도만 조정하지 않는다. 여러 위치와 방향에서 작동해야 한다.
- 필요하면 새 애니메이션 클립을 만들어도 된다.

**허리와 무릎**

- 팔만으로 되면 허리와 무릎을 쓰지 않는다. 다른 자리에 서면 팔만으로 되는 경우에는 처음부터 그 자리로 간다.
- 이미 알맞은 자리에 서 있으면 더 걷지 않고 필요한 만큼만 숙인다. 숙임을 줄이려고 자리를 다시 맞추지 않는다.
- 낮은 물건은 허리와 무릎을 함께 자연스럽게 쓴다.
- 팔을 끝까지 뻗거나 손목을 꺾어야 하면 "팔만으로 되는" 자세로 보지 않는다.

**놓을 자리**

- 가장자리 가까이는 절대적인 규칙이 아니다. 지금 선 위치, 주변 물건, 물건의 크기와 용도, 다시 집기 쉬운 정도, 표면 가장자리까지의 여유로 계산한다. 무작위로 고르지 않는다.

**지켜야 하는 것**

- 직선 보행의 자세와 보폭, 보행 중 상체와 골반의 움직임, 앉기와 일어나기, 카메라, 프레임별 안정성은 그대로 둔다.
- 회전이 들어간 이동의 기록은 이전과 달라져도 된다.

**완료 판단**

- 시험 통과만으로 완료로 보지 않는다. 정면, 측면, 고정 카메라 영상을 직접 보고 고친 뒤, 마지막은 사용자가 영상으로 승인한다.
- 책상, 조리대, 소파 옆, 사물함 위처럼 여러 위치와, 물건을 옮긴 뒤 다시 집는 경우를 함께 본다.

## 3. 확인한 원인 (지난 기록)

**제자리 회전과 멈춤** (`python Private/Tools/spots.py -v <기록>`으로 잰다)

| 기록 | 행동 | 제자리 회전 | 동작 사이의 멈춤 |
|---|---:|---:|---:|
| `HoldDemoShootFollow_30` (시연 영상) | 13 | 6번, 6.2초 | 2번, 0.6초 |
| `LastRepeatCheck_30` / `_60` / `_120` | 50 | 37번, 15~17초 | 28번, 10~11초 |
| `LastRepeatCheck_0` (실제 창) | 30 | 21번 | 16번 |
| `LapCheck_60` | 10 | 6번 | 3번 |
| `LastBackJitter_71` | 60 | 21번 | 19번 |

이전에 "도착 뒤 회전이 거의 없다"고 한 것은 `natural.py`가 도착한 뒤만 쟀기 때문이다. 바라보려고 도는 회전도 위 숫자에 들어 있다.

시연 영상에서 확인할 시점: 15~17초(25cm만 움직이며 107° 회전 뒤 멈춤), 24초(앉기 전 96°), 44~46초(물러나며 돌고 멈춘 뒤 다시 돌며 출발), 54초와 57~59초(이동 없이 113°, 90°), 59초(옆걸음 약 30cm).

**코드** (`Assets/Scripts/Character/OfficeLocomotion.cs`)

- `BeginPivot`은 `room`이 1에서 맞지 않으면 0, 곧 이동량 없는 회전을 고른다. `PivotRoom` 0.8m 안쪽이나 `tightCorner`에서도 그렇다.
- `BeginTurn`은 클립이 맞지 않으면 `StepTurn`(발을 조금씩 옮기는 예전 방식)으로 돈다.
- `Shuffle`(70cm 안쪽의 옆걸음)과 `Depart`(물러나며 돌기)도 `StepTurn`을 쓴다.
- 도착한 뒤 방향이 어긋나면 `MaxAlignments` 3번까지 제자리에서 다시 돈다.
- `WalkRoute`는 직선 구간(`Straights`)을 둘 수 없으면 도착 뒤 도는 경로를 허용한다.

**클립** (`KeiTurns.asset`)

- 서서 도는 작은 턴(`PivotLeft/Right`, `Small`)은 모든 각도를 다루지만 끝이 항상 Stand다. 그래서 돌고 나면 멈춘 다음 출발한다. 이것이 끊겨 보이는 큰 이유다.
- 돌면서 걷기로 이어지는 턴(`StartLeft/Right90`, `StartLeft180`, `StartRight180M` 등)은 90°와 180°뿐이다. 그 사이의 각도가 없다.
- 물러나며 도는 클립, 걷다가 방향을 바꾸며 서는 클립은 없다.

**팔만으로 닿는 범위** (2026-12-28의 기록이다. 어깨를 실제보다 높게 계산하던 때의 값이라 지금은 맞지 않는다. 지금 값은 done.md에 있다)

| 물건 높이 | 팔만으로 | 지금 선택 |
|---|---|---|
| 냉장고 위 101cm | 가능 | 0° |
| 책 더미 위 89cm | 불가능 | 28°, 6cm |
| 책상·사물함 74~75cm | 불가능 | 32°, 7~8cm |
| 조리대 68cm | 불가능 | 40°, 11cm |

어깨는 127cm, 어깨에서 손목까지는 44cm다. 지금의 잡는 방식, 손목 범위, 가구와의 20cm 간격에서 계산한 값이다. 그래서 우선순위 규칙만 넣어서는 숙임이 거의 줄지 않는다. 물건의 자리와 서는 위치가 더 중요하다.

**놓을 자리**

(2026-12-28의 기록이다. 지금은 면 전체에서 자리를 찾는다.) `RestPlace`는 넓이를 검사하지만 물건은 항상 중심에 놓는다. 시연 영상 59초의 옆걸음은 이 때문이다. 컵을 집은 자리 바로 앞에도 놓을 공간이 있었다.

## 4. 제안하는 방법 (지난 기록)

1. 서서 출발하며 도는 턴을 여러 각도(30·60·90·120·150·180°)로 만들어 블렌드 트리로 섞는다. 앞은 Stand, 뒤는 보행 주기의 한 지점(`walkOut`)에 맞춘다. `KeiBuild.Pivots`가 각도별 클립을 만드는 방식을 그대로 쓸 수 있다.
2. 가구 앞에서 떠나는 동작도 첫걸음부터 바깥쪽으로 휘어 걷기로 이어지게 한다. 물러나는 걸음이 꼭 필요하면 전용 클립을 만든다.
3. 도착은 경로에서 방향을 맞춘다. 직선 구간을 둘 수 없으면 다른 방향이나 자리를 고르도록 `ReachPlan.Choose`와 `WalkRoute`의 비용을 함께 본다. 도착 뒤의 재회전은 오차 보정이 아니라 실패를 막는 마지막 수단으로만 남긴다.
4. 이동을 시작하기 전에 "어디에 놓을지, 어디에 어느 방향으로 설지, 어떤 턴으로 출발할지"를 한 번에 정한다.
5. 영역 배치는 `RestPlace` 안에서 후보 위치를 만들어 `ReachPlanner.Rests`에 넘기는 것이 가장 작은 변경이다. 지금 선 자리에서 팔만으로 놓을 수 있는 후보가 있으면 걷지 않는다.
6. 위치 조회는 Unity에서 사물 ID로 가구, 좌표, 상태를 돌려주는 데까지만 만든다. PostgreSQL 저장과 기억은 Python 연동 단계에서 한다.

1번의 클립이 매끄럽게 이어질지는 아직 확인하지 않았다. 먼저 한 각도로 시험하고 화면을 본 뒤 나머지를 만든다.

## 5. 도구와 백업

모두 Git에 없다. 시험하기 전에 Unity를 닫고, Git Bash의 `C:\AI-Unity`에서 실행한다. 기본 도구는 [done.md의 로컬 시험 도구](done.md#로컬-시험-도구)에 있다.

| 하려는 일 | 명령 |
|---|---|
| 책 읽기를 돌리고 손·몸과 책의 거리 측정 | `bash Private/Tools/bookcheck.sh BookCheck_60`. 의자는 앞에 `SEAT=desk_chair_1`, 이름에 `Chair` |
| 마지막 장까지 넘기기 | `bash Private/Tools/bookcheck.sh BookLongCheck_30` |
| 읽는 중과 넘기는 중에 자리 없애기 | `bash Private/Tools/bookcheck.sh BookLostCheck_60`, 화면은 `run.sh copy GrabPlay.Run BookLostShootMovie_30 300` |
| 책 읽기 영상 | `run.sh copy GrabPlay.Run BookShootMovie_30 400`, `python Private/Tools/bookfilm.py BookShootMovie_30 <파일> 1` |
| 컴퓨터 사용을 돌리고 발·소매·손의 거리 측정 | `bash Private/Tools/desk.sh DeskRun_60`, 발은 `python Private/Tools/feetdesk.py DeskRun_60`, 팔걸이는 `rails.py` |
| 의자에서 책 읽기의 팔걸이 측정 | `SEAT=desk_chair_1 bash Private/Tools/desk.sh BookDeskShoot_60`, `python Private/Tools/rails.py BookDeskShoot_60` |
| 컴퓨터 사용 영상 | `bash Private/Tools/desk.sh DeskShootMovie_30`, `python Private/Tools/deskfilm.py DeskShootMovie_30 <파일>` |
| 상태 조회를 매 프레임 실제 모습과 비교 | `bash Private/Tools/desk.sh StateAll_60`, 번호가 오른 이유는 `python Private/Tools/statediff.py Private/TurnWork/StateAll_60.jsonl` |
| 사물에 무작위로 다가가기 (멈춤, 다리 겹침) | `bash Private/Tools/near.sh NearRun_60 <10번 묶음의 수> <순서 번호>` |
| 실제 Unity와 Python의 왕복 | Play 중에 `python Python/check_unity.py`. 창 없이는 사본에서 `run.sh copy BridgeScene.Play <이름>Real_60`을 뒤에 띄운다 |
| Python 시험 | `python -m unittest discover -s Python/tests` |
| 자동 시험 (지금 321개) | `bash Private/Tools/test.sh copy <이름>`, 원본은 `orig` |
| 전체 회귀 시험 | `bash Private/Tools/full.sh` |
| 무작위 목적지 60곳씩 걷기 | `bash Private/Tools/roams.sh "1 2 3" [fps]` |
| 다리 겹침과 발 간격 측정 | `python Private/Tools/legs.py -v <기록>` |
| 전후 비교 영상 | `filmwalk.sh now`, `filmlegs.sh`(이전), `comparewalk.py <이전> <현재> <파일>` |
| 숙임과 손의 속도·경로 측정 | `python Private/Tools/arms.py [-v] <기록>` |
| 집기 10번을 돌리고 바로 측정 | `bash Private/Tools/armrep.sh ArmRepeatCheck_60 <반복 수>` |
| 고른 자세·자리와 이유, 계산 시간 보기 | `bash Private/Tools/planpick.sh PlanRepeat_60` |
| 실패한 시험에서 무엇이 길을 막는지 보기 | `bash Private/Tools/failprobe.sh "<시험 이름>"` |
| 계산한 손의 길과 실제 길 비교 | `bash Private/Tools/wayprobe.sh` |
| 팔 전후 비교 영상 | `filmarms.sh now`, `filmarms.sh before`, `comparearms.py <이전> <현재> <파일>` |
| 제자리 회전과 멈춤 측정 | `python Private/Tools/spots.py -v <기록>` |
| 반복을 돌리고 멈춤, 회전, 다리, 생각한 시간을 함께 측정 | `bash Private/Tools/halts.sh ArriveRepeatCheck_60 <반복 수>` |
| 미리 걸어 본 길과 실제 길 비교 | `TRACE=1 bash Private/Tools/arriveprobe.sh ArriveRepeatCheck_60 <반복 수>` |
| 한 시험에서 손의 단계와 가구 접촉 보기 | `bash Private/Tools/retryprobe.sh <시험 이름>` |
| 집기 반복 (30·60·120fps, 실제 창, 불규칙 간격) | `bash Private/Tools/rep.sh` |
| 걷기·앉기 비교 | `bash Private/Tools/reg.sh` |
| 이전과 현재를 같은 카메라로 촬영 | `bash Private/Tools/film.sh` (이전 버전의 백업 경로를 바꿔서 쓴다) |
| 사진 모아 보기 | `python Private/Tools/strip.py <기록> <이름> body,side,hand <처음> <끝> <장수>` |
| 턴과 걸음 클립 만들기 | 검증 사본의 `KeiBuild.cs` (`Run`, `Steps`, `Pivots`, `All`) |

- 로컬 씬의 놓을 면은 `desk_top`, `locker_top`, `counter_top`, `fridge_top`, `desk_stack`이다. 면 위의 소품에는 충돌체를 붙였다. 씬은 `GrabScene.Run`으로 만든다.
- 로컬 씬의 책에는 `BookScene.Run`이 `Book`을 붙인다. 읽기 작업 직전은 `Private/Backup/2026-12-29/before-reading/`, 직후는 `reading/`에 있다.
- 책상과 컴퓨터는 `DeskScene.Make`가 `OfficeWalk`에 만든다. 작업 직전은 `Private/Backup/2026-12-30/before-desk/`, 직후는 `desk/`에 있다.
- 영역 작업 직전은 `Private/Backup/2026-12-29/before-areas/`, 영역 작업 직후는 `areas/`, 미리 걸어 보기를 넣은 뒤의 도구는 `foresight/`, 팔 작업 직전은 `before-arms/`, 팔 작업 직후는 `arms/`, 다리 작업 직전은 `before-legs/`, 그 전은 `Private/Backup/2026-12-28/before-turns/`에 있다. 클립, 컨트롤러, 씬, Editor 스크립트, 도구, 위 표의 기록이 들어 있다. 코드는 Git에서 꺼낸다.
- 캡처 원본은 `Private/Mocap/`이다. 걷다가 180° 도는 자료는 있지만 물러나는 걸음은 없다. 새 자료를 받으려면 출처와 라이선스를 확인하고 사용자에게 먼저 묻는다.
- `reg.sh`는 전체 기록을 한 바이트씩 비교한다. 회전을 바꾸면 달라지는 것이 정상이다. 직선 보행은 `KeiCasual`과 출발·정지 클립이 그대로인지와 회전이 없는 구간(`near130`~`near320`)으로, 앉기는 앉기 시작한 뒤의 구간으로 비교하도록 바꿔야 한다.
- 손가락과 손의 최종 위치는 프레임이 끝난 뒤에만 맞다. 시험에서는 `AfterAll`로 읽는다. `yield return null` 뒤에 읽으면 클립의 손가락이 나온다.
- 원본에서 시험하면 `ProjectSettings/ProjectSettings.asset`이 바뀐다. 시험 전에 깨끗했으면 `git checkout -- ProjectSettings/ProjectSettings.asset`으로 되돌린다.
- 새 스크립트의 `.meta`는 사본에서 만들어진 것을 원본에 복사한다.
- 기록 이름은 `_30`, `_60`처럼 프레임 수로 끝나야 한다. 빠뜨리면 수천 fps로 돈다. 같은 프로젝트에서 두 실행을 동시에 시작하지 않는다.
- 이름에 `Grip`이 들어간 `GrabPlay` 기록은 짧은 순서만 실행한다. 반복에는 쓰지 않는다. 횟수는 환경 변수 `ROUNDS`다.
- 물건끼리의 겹침은 가구 검사(`BUMP`)에 나오지 않는다. `gap.py`와 영상으로 본다.

## 6. 작업 규칙

- 워크트리를 쓰지 않고 `C:\AI-Unity`에서 직접 작업한다. 작업을 마치면 커밋하고, push는 매번 먼저 묻는다.
- `.gitignore`와 `Assets/Scenes/Office.unity`의 커밋되지 않은 변경은 이 작업의 것이 아니다. 커밋하거나 되돌리지 않는다.
- 구매 에셋, 클립, 영상, 로컬 씬은 커밋하지 않는다. 로컬 씬과 클립은 바꾸기 전에 백업한다.
- 특정 가구나 물건에만 맞춘 값을 넣지 않는다.
