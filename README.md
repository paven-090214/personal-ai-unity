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

- `Assets/Private/Scenes/OfficeWalk.unity`에서 Play → Game을 열면 케이가 사무실 가구를 피해 소파 뒤로 걸어간다. Fixed에서 바닥을 클릭하거나 소파 뒤·책상 옆·출발점을 선택하면 이동 중에도 목적지가 바뀐다. 취소를 누르면 한 걸음 정도 감속하며 멈춘다. 크게 방향을 바꿀 때는 걸으면서 돌고, 턴이 지나갈 공간이 없을 때만 제자리에서 돈다. 정지 상태에서 좌·우 90°로 같은 턴을 시험한다. 정면·측면에서는 격자 위에서 발 접촉을 관찰한다.
- **시작 위치**는 정지 상태에서 자세를 초기화한다. **전신 추적**은 가구를 가리고 케이를 따라가며 **경로 표시**는 남은 경로를 그린다. 실패 시 상태 줄에 사유가 표시된다.
- `Assets/Private/Scenes/KeiWalk.unity`에서 Play → Game을 열면 두 주기 보행이 시작된다. 대기, 직선 걷기, 방향 전환을 고르고 직선 걷기에서는 출발·정지, 연속 걷기, 10초 이상을 선택한다. 일시 정지, 0.5배속, 반복, 머리 물리를 전환할 수 있다. 격자 한 칸은 25cm다.
- 걸음은 `KeiCasual`, 서 있는 자세는 `KeiStand` 한 가지씩만 사용한다. 두 클립은 로컬 `Assets/Private/Resources/`에 있다.
- **방향 전환**은 걸으며 도는 턴만 사용한다. 좌·우 90°는 두 걸음, 180°는 세 걸음에 돈다. 왼쪽 버튼을 누르면 **서서 바로 턴**, 걷다가 돌고 멈추는 **걷다가 턴**, 돌고 나서도 걷는 **계속 걷기** 순서로 바뀐다. 위쪽의 45°는 카메라 시점이다. 로컬 턴 클립이 없으면 이 메뉴는 동작하지 않는다.
- 사무실 이동의 턴 영상은 `Private/OfficeTurn.mp4`에 있다.
- 구매 에셋 없이 이동 코드를 시험하려면 Unity에서 Window → General → Test Runner → PlayMode → Run All을 누른다.
- 동작은 [ACCAD / The Ohio State University의 Open Motion Project](https://accad.osu.edu/research/motion-lab/mocap-system-and-data) Female 1 자료를 [CC BY 3.0](https://creativecommons.org/licenses/by/3.0/)에 따라 발췌하고 케이에 맞게 변환했다. 변환 내역은 로컬 `Assets/Animations/ACCAD/NOTICE.txt`에 있다.
- `Assets/Private/Scenes/Office.unity`에서는 방향키나 WASD로 케이를 직접 움직인다. 이 씬만 예전 걸음을 사용한다.
- 예전 비교 씬 5개와 사용하지 않는 클립은 로컬 `Private/Unused_2026-12-27/`에 보관한다.
- 2단계 진행 중. 사무실 검증 씬에서 경로 탐색, 곡선 보행과 목적지 변경을 시험한다. 머리카락과 의상 개선은 병행한다.
- Unity 6000.1.4f1에서 패키지 설치, 컴파일, Office 씬 Play 및 재열기를 검증했다.
- 비공개 씬에 Fixed 카메라와 Humanoid Idle/Walking을 적용했다. 검증용 프로젝트에서 실제 Play 전환과 이동을 확인했다. [검증 결과](docs/done.md)와 [남은 작업](docs/todo.md)을 참고한다.
