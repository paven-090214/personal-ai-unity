# Personal AI Unity

가상 생활 공간에서 스스로 상황을 인식하고, 행동을 결정하며, 사물과 상호작용하는 개인 AI 에이전트 케이의 3D 환경 프로젝트.

## 프로젝트 목적

기존 [personal-ai](https://github.com/paven-090214/personal-ai)가 케이의 대화·기억·일정·추론을 담당한다면, 이 프로젝트는 케이의 신체와 가상 생활 환경을 담당한다.

사용자가 버튼을 눌러 정해진 애니메이션을 재생하는 캐릭터 뷰어가 최종 목표가 아니다. 사용자가 입력하지 않는 동안에도 케이가 현재 상황과 자신의 상태를 고려하여 할 일을 정하고, 실제 가상 공간에서 그 일을 수행하도록 만드는 것이 목표다.

## 핵심 목표

- [ ] 케이의 3D 모델과 독립적인 생활 공간 구성
- [ ] 공간 이동, 애니메이션 및 사물 상호작용
- [ ] 사물·위치·환경·캐릭터 상태를 AI가 활용할 수 있는 형태로 표현
- [ ] Python AI와 Unity 간 양방향 통신
- [ ] 상황 인식 → 행동 결정 → 실행 → 결과 확인 → 재계획의 자율 순환
- [ ] 사용자 대화, 자율 행동, 기억, 일정 연결
- [ ] 행동 결과와 경험을 기억하고 이후 자율 행동에 활용
- [ ] Fixed 및 Follow 카메라를 이용한 생활 관찰과 모드 전환
- [ ] 음성, 표정, 립싱크 및 생활 공간의 지속적인 개선

## 전체 구조

```mermaid
flowchart LR
    U[사용자] <--> AI[Python Personal-AI]
    AI <--> M[(기억 · 일정 · 문서)]
    AI -->|행동 요청| W[Unity]
    W -->|환경 상태 · 실행 결과| AI
    W --> C[케이 3D 캐릭터]
    W --> E[생활 공간 · 사물]
```

| 영역 | 담당 |
| --- | --- |
| Python Personal-AI | 대화, 기억, 상황 판단, 목표 선정, 행동 계획 |
| Unity | 캐릭터, 물리 환경, 경로 탐색, 애니메이션, 사물 상태, 행동 실행 |
| 연결 계층 | 상태 조회, 행동 요청, 진행/실패/완료 전달 |
| 카메라 | 사용자의 시점 제어 및 관찰 (케이의 자율 행동과 독립) |

LLM이 관절이나 좌표를 프레임마다 직접 제어하는 방식은 초기 목표가 아니다. 행동 단위는 구현된 능력(이동, 앉기, 사물 조작 등)을 사용하되, 어떤 행동을 언제 어디서 할지는 AI가 환경과 맥락에 따라 결정한다. 미리 정의된 능력이 있다는 사실은 자율적인 행동 선택과 모순되지 않는다.

## 기술 및 도구 (후보)

- Unity: 초기 프로젝트는 설치된 6000.1.4f1과 Universal Render Pipeline(URP) 17.1.0 사용
- C#: Unity 런타임 및 환경·캐릭터 제어
- Blender: 모델 편집과 리깅 보완
- Animator, NavMesh: 기본 애니메이션 및 경로 탐색
- IK: 손·발과 사물의 접촉 보정 (필요 시)
- Python, LangChain, Ollama, PostgreSQL/pgvector: 기존 Personal-AI 활용
- HTTP 또는 WebSocket + JSON: 연결 방식 후보

케이는 VRM 1.0과 UniVRM 0.131.5, 사무실은 경량 FBX와 URP Lit을 사용한다. 통신 라이브러리는 미정이다.

## 저장소 구성

```text
AI-Unity/
├── AGENTS.md
├── README.md
├── ROADMAP.md
├── docs/
│   ├── design.md
│   ├── todo.md
│   └── done.md
├── Assets/
│   ├── Scenes/Office.unity
│   ├── Scripts/
│   ├── Tests/
│   └── Settings/
├── Packages/
├── ProjectSettings/
├── .gitattributes
└── .gitignore
```

공개 저장소에는 코드, 프로젝트 설정, 기본 씬과 문서를 보관한다. 구매 ZIP, 모델, `Assets/Private/`, `Private/`, `docs/view/`는 Git에서 제외한다. `Assets/Animations/`에는 FBX 클립과 해당 클립을 참조하는 컨트롤러를 함께 로컬에 보관한다.

Git에서 관리하는 `Assets/Scenes/Office.unity`는 구매 에셋 없이 열리는 기본 씬이다. 케이와 사무실을 함께 확인하려면 로컬의 `Assets/Private/Scenes/Office.unity`를 연다. 기본 씬은 이미 추적 중이므로 구매 모델 참조가 추가된 편집본은 커밋에서 제외해야 한다.

## 개발 문서

- [ROADMAP.md](ROADMAP.md): 전체 단계, 의존성, 단계별 완료 기준
- [docs/design.md](docs/design.md): 기술 구조, 데이터 흐름, 설계 결정 및 미확정 사항
- [docs/todo.md](docs/todo.md): 현재 단계에서 실제 수행할 작업 및 시험
- [docs/done.md](docs/done.md): 완료한 작업과 확인 근거

## 개발 원칙

1. 기존 Personal-AI를 다시 구현하지 않는다.
2. 먼저 Unity 단독으로 모델과 환경이 정상 작동하는지 확인한다.
3. 완성된 맵이나 최종 모델을 기다리지 않고 임시 공간에서 자율 행동 연동을 검증한다.
4. 테스트용 수동 실행·가짜 AI는 개발 수단일 뿐, 자율성 완료로 간주하지 않는다.
5. 실제 실행 결과를 확인하기 전까지 AI가 행동을 완료했다고 기억하지 않는다.
6. 작은 기능 단위로 구현하고 검증한 후 Git에 반영한다.
7. 모델링과 미술 작업은 AI 보조를 적극 활용하고, 사용자는 산출물과 통합 결과를 검토한다.

## 리소스 및 공개 범위

개인 사용을 위한 프로젝트로, 구매한 캐릭터 모델과 기타 제3자 리소스는 각 라이선스를 따른다. 개인 이용이라고 해서 수정, 외부 AI 서비스 업로드, Git 저장소 업로드 또는 재배포가 자동으로 허용되는 것은 아니다.

원본·수정본의 공유 가능 여부를 검토하기 전에는 공개 저장소나 외부 서비스에 업로드하지 않는다. 기존 게임의 맵을 그대로 복제하지 않고, 원하는 분위기와 기능을 갖는 독자적인 생활 공간을 설계한다.

## 현재 상태

### 사무실 이동과 보행 검증

- 기본 보행은 ACCAD 일상(Casual)이다. `Assets/Private/Scenes/OfficeWalk.unity`에서 Play → Game을 열면 케이가 사무실 가구를 피해 소파 뒤로 걸어간다. Fixed에서 바닥을 클릭하거나 소파 뒤·책상 옆·출발점을 선택하면 이동 중에도 목적지가 바뀐다. 취소를 누르면 한 걸음 정도 감속하며 멈춘다. 크게 방향을 바꿀 때는 걸으면서 돌고, 턴이 지나갈 공간이 없을 때만 제자리에서 돈다. 정지 상태에서 좌·우 90°로 같은 턴을 시험한다. 정면·측면에서는 격자 위에서 발 접촉을 관찰한다.
- 99b3de3의 `OfficeWalk_2.mp4` 1:54~2:19에서 개선 동작으로 소파 뒤와 책상 옆을 선택하면 회전 후 경로 차단이 발생했다. 재현 조건은 해당 커밋에서 프레임을 제한하지 않고 Play → Game을 실행하는 것이다. 출발 직후의 미세 이동량을 월드 좌표 차이로 계산해 회전 제한을 반복해서 넘었다.
- **동일 경로 비교**는 정지 상태에서 출발 위치와 방향을 복원하고 이전·개선 순서로 소파 뒤 → 책상 옆 → 출발점을 방문한다. 두 방식은 같은 보행 클립과 자세를 사용하고 출발·정지·조향·회전을 비교한다. **시작 위치**는 정지 상태에서 자세를 초기화한다. **전신 추적**은 가구를 가리고 케이를 따라가며 **경로 표시**는 남은 경로를 그린다. 실패 시 상태 줄에 사유가 표시된다.
- `Assets/Private/Scenes/KeiWalk.unity`에서 Play → Game을 열면 두 주기 보행이 시작된다. 방향 전환을 선택하면 좌 90°, 우 90°, 180° 턴을 볼 수 있다. 왼쪽 아래 케이 개선안 버튼은 기존 StrideReview 동작과 전환한다. ACCAD 일반(Natural)도 비교할 수 있다.
- 두 씬의 기본 보행은 로컬 `Assets/Private/Resources/KeiCasual.anim` 사본과 자세 보정을 사용한다. 사본이 없으면 기존 Casual과 자세 보정을 사용한다. **KeiWalk**의 ACCAD 일상 → 직선 걷기 → 케이 개선안에서 원본, 발 높이, 발 고정, 발목 회전, 양발 간격, 자세, 전체를 골라 같은 클립을 처음부터 비교한다. **보행 클립 사본**은 사본이 있을 때 표시된다. 발 보정 버튼은 실제 적용 여부를 표시한다.
- **방향 전환**은 걸으며 도는 턴만 사용한다. 좌·우 90°는 두 걸음, 180°는 세 걸음에 돈다. 왼쪽 아래 버튼을 누르면 **서서 바로 턴**, 걷다가 돌고 멈추는 **걷다가 턴**, 돌고 나서도 걷는 **계속 걷기** 순서로 바뀐다. 45° 회전과 제자리 회전 비교는 제거했다. 위쪽의 45°는 카메라 시점이다. 로컬 턴 클립이 없으면 이 메뉴는 동작하지 않는다.
- 사무실 이동의 턴 영상은 `Private/OfficeTurn.mp4`에 있다.
- 구매 에셋 없이 이동 코드를 시험하려면 Unity에서 Window → General → Test Runner → PlayMode → Run All을 누른다.
- 이전 제자리 회전과 비교한 영상은 `Private/WalkTurnComparison.mp4`에 있다.
- 비교 영상은 `Private/KeiWalkComparison.mp4`에 있다. 머리 물리 켬·끔, 0.5배속, 정면과 측면 격자로 보행과 회전을 확인한다.

### 이전 비교 씬

- 보행 연결 비교는 `Assets/Private/Scenes/StrideReview.unity`를 열고 Play → Game에서 진행한다. ACCAD 일상 또는 일반을 선택한 뒤 연속 걷기와 아래쪽의 개선안/기존 방식 버튼으로 두 주기를 비교한다. 10초 이상은 개선안에서만 선택할 수 있다. 정면·측면·후면·45°에 격자가 표시되며 메뉴 숨기기로 화면을 확보할 수 있다.
- 발 보정은 기본적으로 꺼져 있다. 출발·정지는 Stand에서 걷기나 회전을 거쳐 다시 Stand로 돌아간다. Wait의 손동작은 ACCAD 일반의 단일 대기에서 관찰한다. 로컬 영상은 `Private/StrideComparison.mp4`에 있다.
- 보행과 머리 물리를 비교하려면 `Assets/Private/Scenes/MotionLab.unity`를 열고 Play 후 Game 탭에서 ACCAD 일상 또는 일반을 선택한다. 격자 고정은 25cm 간격의 바닥과 그림자를 보여 준다. 연속 걷기는 두 주기를 재생한 뒤 대기로 돌아간다. 방향 전환과 대기 → 동작 → 대기를 선택하면 회전 전후를 비교할 수 있다.
- 아래 버튼으로 일시 정지, 0.5배속, 반복, 머리 물리와 발 보정을 전환한다. 발 보정은 기본적으로 꺼져 있고 머리 물리를 꺼도 옷자락은 움직인다. 반복은 시작 위치에서 다시 재생한다. 로컬 비교 영상은 `Private/MotionLabComparison.mp4`에 있다.
- 케이의 동작 비교는 Unity에서 `Assets/Private/Scenes/MotionReview.unity`를 열고 Play를 누른 뒤 Game 뷰에서 마우스로 조작한다. 기본값은 ACCAD 일상 보행과 45° 시점이다. 상단에서 동작 원본을, 가운데에서 대기·직선 걷기·방향 전환을 고른다. 맨 아래에서 Fixed·정면·측면·45°를 전환한다. 대기는 반복되고 걷기와 회전은 한 번 재생된다. 다시 보기를 누르면 처음부터 재생한다.
- 기존 IK 끔과 전체 IK는 같은 원본을 사용한다. ACCAD 일상은 Stand와 Casual, 일반은 Wait와 Natural을 사용한다. 두 후보의 회전은 같은 Turn이다. [ACCAD / The Ohio State University의 Open Motion Project](https://accad.osu.edu/research/motion-lab/mocap-system-and-data) Female 1 자료를 [CC BY 3.0](https://creativecommons.org/licenses/by/3.0/)에 따라 발췌하고 FBX로 변환했다. 변환 내역은 로컬 `Assets/Animations/ACCAD/NOTICE.txt`에 있다.
- 동작 비교는 Unity에서 `Assets/Private/Scenes/GaitComparison.unity`를 열고 Play를 누른 뒤 Game 뷰에서 숫자 키를 사용한다. `1`은 기존 동작, `2`는 차분한 보행(기본값), `3`은 팔 움직임을 줄인 단정한 보행이다. 전환할 때마다 시작 지점으로 돌아간다.
- 자동 왕복 관찰은 Unity의 Project 창에서 `Assets/Private/Scenes/FixedWalkDemo.unity`를 열고 Play를 누른다. 케이가 2초 대기한 뒤 1.7m를 걷고, 다시 2초 대기한 뒤 돌아온다. 수동 조작은 같은 폴더의 `Office.unity`에서 시험한다.
- 2단계 진행 중. 사무실 검증 씬에서 경로 탐색, 곡선 보행과 목적지 변경을 시험한다. 머리카락과 의상 개선은 병행한다.
- Unity 6000.1.4f1에서 패키지 설치, 컴파일, Office 씬 Play 및 재열기를 검증했다.
- 비공개 씬에 Fixed 카메라와 Humanoid Idle/Walking을 적용했다. 검증용 프로젝트에서 실제 Play 전환과 이동을 확인했다. [검증 결과](docs/done.md)와 [남은 작업](docs/todo.md)을 참고한다.
