# Personal AI Unity 완료 기록

완료한 작업, 확인한 결과, 변경한 설계 및 관련 커밋을 시간순으로 기록한다.

## 2026-12-25 — 초기 개발 문서 작성

- README: 프로젝트 목표, 기존 Personal-AI와 Unity 사이의 책임 분리
- ROADMAP: 준비부터 자율 생활 및 시각적 고도화까지의 단계별 계획
- TODO: 첫 단계 환경 구축, 모델 구매 조건 및 Unity 설치의 확인 항목
- Design: 자율 행동 순환, 환경 정보, 행동 계약, 실패 처리 초안
- Done: 완료 기록 형식 준비

검증: Markdown 코드 블록의 열고 닫힘과 문서 내부 상대경로 링크의 실제 파일 존재 여부를 점검했다. Unity 설치·모델 구매·모델 가져오기·맵 구현·AI 연결이 완료된 것은 아니다.

커밋: 아직 없음.

## 2026-12-25 — 0단계 프로젝트 및 로컬 Git 구성

- 설치된 Unity 6000.1.4f1의 Universal 3D 템플릿으로 프로젝트를 구성했다. 기본 씬은 카메라, 방향광, Global Volume이 있는 `Assets/Scenes/Office.unity`다.
- URP 17.1.0에 맞게 설정의 리소스 참조를 정리했다. Visual Studio 2022용 연동 패키지를 매니페스트에 지정했다.
- 기존 Git 저장소의 브랜치를 `main`으로 설정하고 `origin`을 연결했다. 원격 브랜치가 없는 상태를 확인했다.

검증: 에셋과 .meta 10쌍, 씬 등록 정보, 프로젝트와 내장 렌더링 패키지의 GUID 참조, URP 버전을 파일 기준으로 검사했다. Git 제외 규칙은 `git check-ignore`로 확인했다.

미검증: Editor가 유효한 라이선스를 찾지 못해 패키지 설치, 컴파일, 씬 실행 및 재열기를 확인하지 못했다. Unity Hub에서 라이선스 활성화 후 재시험한다.

## 2026-12-25 — Unity 프로젝트 실행 검증

- 라이선스 활성화 후 Unity 6000.1.4f1에서 패키지를 설치하고 컴파일했다. URP 17.1.0과 Visual Studio 연동 패키지 2.0.22를 확인했다. Unity가 생성한 패키지 잠금 파일, Visual Studio 구성과 렌더링 설정 변경을 반영했다.
- Direct3D 11을 사용하는 Editor 배치 모드에서 Office 씬을 열었다. Play 진입 후 20프레임에서 Main Camera와 Directional Light를 확인하고 편집 모드로 복귀했다. 시험 중 오류 0건, 종료 코드 0이었다.
- 첫 재열기 시도에서 배치 모드와 호환되지 않는 `-openfile` 옵션 때문에 Editor가 종료됐다. 해당 옵션을 제거하고 새 프로세스에서 프로젝트를 다시 열었다. Unity 씬 API로 Office를 열어 루트 오브젝트 3개, 카메라, 조명을 확인했다.
- 임시 검증 스크립트를 제거한 뒤 다시 컴파일해 정상 종료를 확인했다. 로그는 로컬 `Logs/Compile.log`, `Logs/PlayTest.log`, `Logs/SceneReopen.log`, `Logs/FinalCompile.log`에 있다.

남은 작업은 모델 구매 조건과 원본 파일 확인, 모델 호환성에 따른 Unity 버전 및 렌더 파이프라인 재검토다.

## 2026-12-25 — 구매 모델 확인 및 Unity 가져오기

- 원본 `kei_v1.0.zip`과 `office_v1.2.zip`은 프로젝트 루트에 보존했다. 두 ZIP의 무결성과 작업 복사본의 원본 일치 여부를 확인했다.
- [케이](https://booth.pm/ko/items/8323088)는 小凪 제작 모델이다. 동봉 안내문은 조건부 수정 및 변환을 허용하고 재배포를 금지한다. VRM 메타데이터에는 개인 비영리 이용, 출처 표기 필수, 별도 허가받은 사용자만 아바타 사용 가능으로 표시되어 있다.
- [사무실 유료판](https://booth.pm/ko/items/5456364)은 Clip Studio 외부 사용과 수정이 허용되며 재배포는 금지된다. 두 상품 모두 외부 서비스에 파일을 올리거나 비공개 저장소에 공유하는 범위는 확인되지 않아 로컬에만 보관한다.
- 케이 ZIP에는 VRM 1.0, FBX, PMX, 이미지 및 모델용 Unity 패키지가 들어 있다. 모델용 패키지에는 UniVRM 코드가 없어 [UniVRM 0.131.5](https://github.com/vrm-c/UniVRM/releases/tag/v0.131.5)를 별도로 설치했다. 첫 가져오기에서 셰이더를 찾지 못해 설치 완료 후 URP를 명시하고 다시 가져왔다.
- 케이의 작업 복사본은 `Assets/Private/Kei/kei_v1.0.vrm`이다. MToon10 재질 11개, 유효한 사람형 리그와 뼈 53개를 확인했다. 표정 18개 중 눈 깜빡임, 입 벌리기, 웃음에서 얼굴 형태가 변했다. 기본 자세의 렌더링 범위는 약 1.42 × 1.88 × 0.67m이며 애니메이션 클립은 0개다.
- 사무실 ZIP에는 고해상도·경량 FBX, Blender 4.2 파일 및 Clip Studio 파일이 있다. `Private/Blender/office_v1.2.blend`에서 Blender 5.3.1로 이미지 10개를 추출했다. `Assets/Private/Office/office_v1.2_low.fbx`의 재질 11개에 URP Lit을 적용하고 투명 유리 외 10개에 색상 이미지를 연결했다. 바닥은 노멀 맵도 사용한다.
- 임시 씬에서 모델을 각각 렌더링해 `Private/KeiPreview.png` 및 `Private/OfficePreview.png`에 저장했다. 맵의 바닥 높이는 약 -0.12m다. 기존 Office 씬에 배치는 보류했다.
- Unity 6000.1.4f1과 URP 17.1.0을 유지했다. [Unity 지원 정책](https://unity.com/releases/unity-6/support)에 따라 장기 지원 버전 전환은 별도 검증한다. 임시 검사 코드를 제거하고 최종 컴파일 종료 코드 0을 확인했다. 로컬 로그는 `Logs/AssetCheck2.log`, `Logs/MapBind.log`, `Logs/Preview2.log`, `Logs/AssetFinal.log`에 있다.

## 2026-12-25 — 후속 설계 결정 및 기록 보완

- 관찰 카메라 방향을 결정했다. 1단계 Fixed(5번째 이미지 구도), 이동 검증 이후 Follow 및 전환 버튼, 후속 Preset/Free/Auto 모드 순으로 진행한다.
- 자율 행동과 경험 기반 학습을 구분하며 기존 기억 시스템을 활용하는 방향을 결정했다. LLM 가중치 학습은 초기 범위가 아니다.
- 실제 독서는 Unity의 책 상호작용과 Personal-AI의 문서 읽기·책갈피 기능을 연결하는 방향으로 정했다.
- Git 추적 씬의 비공개 에셋 참조 문제를 점검하고, 필요하면 시험 씬과 구매 에셋을 사용하는 씬을 분리하는 방안을 추가했다.
- 원본 에셋 두 ZIP을 분석용으로 ChatGPT 대화에 제공했다. 이전 기록의 로컬 보관 방침과 실제 제공 사실을 구분한다. 해당 제공에 대한 라이선스 허용 범위는 확인되지 않았으며, 추가 외부 업로드나 원격 공유 전 확인이 필요하다.

커밋 정보 보완: 구매 모델 확인 및 가져오기 작업은 Codex 보고 기준 로컬 커밋 `072f8d5`에 기록되었고 보고 당시 원격 푸시는 하지 않았다고 전달받았다. 실제 Git 로그 및 이후 푸시 여부는 로컬 저장소에서 확인해야 한다. 이 후속 문서 수정에 대한 별도의 신규 커밋은 확인되지 않았다.

검증: 문서에 합의된 방향을 반영했다. Fixed/Follow 카메라, 애니메이션 및 이동, 경험 학습, 실제 독서, 씬 분리는 구현 완료로 기록하지 않는다. 실제 Unity/Git 검증 이후 기록을 추가한다.

## 2026-12-25 — Fixed 카메라와 Humanoid 검증

- 기존 `Assets/Scenes/Office.unity`는 Git 기준 변경이 없다. Editor에 미저장 변경이 있어 별도 `Private/CheckProject`에서 Play를 실행했다. 검증한 씬과 원래 프로젝트의 `Assets/Private/Scenes/Office.unity`는 바이트 단위로 일치하고 원래 Editor의 가져오기 기록도 확인했다. 열린 Editor의 미저장 내용은 저장하거나 변경하지 않았다.
- [KinemIQ v1.0](https://github.com/Kinemiq/free-game-animations/releases/tag/v1.0)의 Quaternius CC0 원본에서 마네킹과 Idle_relaxed, Walk_forwards를 사용했다. 두 클립은 마네킹 Avatar를 공유하며 케이의 Humanoid 리그에서 실행된다. Idle 2.5초, Walking 1.3초다.
- Fixed 카메라는 위치 (-3.48, 1.97, -5.48), 회전 (11°, 31.5°, 0°), 수직 시야각 59°다. 조명은 방향광 강도 1.08, 그림자 강도 0.65다. 케이와 사무실의 크기 배율은 1이다. 첫 구도에서 의자에 가려져 시작점을 오른쪽 통로로 조정했다.
- `Private/CheckProject/Logs/FinalPlay.log`와 `Review16x9.log`에서 Idle → Walking → Idle, 1.7m 이동, 카메라 위치·회전 변화 0, 루트 모션 비활성, 정상 종료를 확인했다. 수동 입력은 끄고 모터에 속도를 직접 전달했다. 2:1 캡처는 `Private/Frame22.png`, `Private/Frame46.png`, 16:9는 `Private/Review16x9.png`에 있다.
- 16:9에서 시작 자세의 전신이 보였으며 실제 바닥 기준 최저점은 약 7mm 위였다. 걷기 중 최저점은 캐릭터 원점 기준 -16.35~+15.07mm였다. 원점이 바닥보다 10mm 높으므로 실제 바닥 기준 약 -6~+25mm다. 발목의 높이 변화는 약 20cm였다.
- 첫 검증 사본의 VRM 가져오기에서 셰이더를 찾지 못해 재가져오기로 해결했다. URP가 실시간 면광원 3개에 경고를 출력했다. 원래 Editor에서 직접 키 입력과 Game 뷰는 미검증이다.
- Git 인덱스에서 추출한 `Private/CleanProject`는 기본 씬의 루트 3개, 누락 컴포넌트 0개, 두 Humanoid 클립을 확인했다. 구매 모델, 비공개 씬, 미리보기는 Git 제외 대상이다.
- 원본 ZIP은 이전 검사 당시 프로젝트 루트에 있었지만 이번에는 찾지 못했다. 작업용 VRM과 FBX, Blender 복사본은 남아 있고 Unity 에셋은 검증 사본과 일치한다. 원본 ZIP의 현재 위치는 미확인이다.

## 2026-12-25 — Fixed 카메라 자동 왕복 시연

- 비공개 Office 씬을 바탕으로 `Assets/Private/Scenes/FixedWalkDemo.unity`를 추가했다. 수동 입력은 이 씬에서만 껐다. `FixedWalkDemo`는 모터에 이동 속도를 전달하며, 양쪽 끝에서 2초씩 기다리고 1.02m/s로 1.7m를 왕복한다.
- 검증용 Unity 프로젝트에서 Play를 실행해 30fps 기준 17초 동안 두 번의 왕복과 다음 출발을 확인했다. Idle과 Walking 전환, 양 끝 위치, 이동 방향, 카메라 고정과 루트 모션 비활성 검사를 통과했다. 로컬 로그는 `Private/CheckProject/Logs/DemoPlay.log`에 있다.
- 원래 프로젝트에 새 씬과 스크립트가 검증본과 동일하게 저장됐음을 확인했다. 열린 Editor의 미저장 작업과 기존 씬은 보존했다.

## 2026-12-25 — Idle, Walk, Turn 비교 검증

- `docs/view/walk_1.mp4`의 2.6초와 2.7초 사이에 정면에서 후면으로 바뀌었다. 기존 모터에서 속도의 방향을 즉시 회전에 적용하는 것이 원인이다. 원본 마네킹과 케이에서 클립당 60개 시점을 샘플링했다. Idle_relaxed 평균 발목 간격은 마네킹 50.7cm, 케이 44.4cm이고, Walk_forwards 최대 왼쪽 무릎 굽힘은 각각 87.7°, 82.4°였다. 넓은 자세와 큰 굽힘이 원본에서도 관찰됐다.
- [KinemIQ CC0 팩](https://github.com/Kinemiq/free-game-animations)의 동봉 이용 조건을 확인했다. Walk_formal과 Idle_talking을 추가했다. Walk_formal도 케이에서 무릎 굽힘이 84.2°여서 두 개선안 모두 발과 손의 IK 보정을 적용했다. Idle_arms_folded_waiting은 팔짱 자세라 비교에서 제외했다.
- `Assets/Private/Scenes/GaitComparison.unity`의 Play 기본값은 2번이다. 1번은 기존 Idle_relaxed와 Walk_forwards, 2번은 같은 클립에 자세·보행 보정, 3번은 Idle_talking과 Walk_formal에 좁은 자세와 작은 팔 움직임을 적용한다. 기존 컨트롤러와 FixedWalkDemo 씬을 유지했다.
- 검증 사본에서 30fps로 각 13초씩 시험했다. 기존/2번/3번 순서로 대기 발목 간격은 48.5/19/17cm, 걷기 구간 최대 왼쪽 무릎 굽힘은 85.3/53.1/52.1°였다. 프레임당 최대 회전은 180/4.17/4.17°였다. 2번과 3번에서 지지 발목의 한 걸음 내 최대 이동은 3.1/3.7mm, 신발 최저점은 바닥 위 0.8~3.7/0.8~4.2mm였다.
- 머리카락 6개와 옷자락 5개 Spring Bone 체인의 설정을 유지했다. 캐릭터 기준 뒤쪽 머리카락과 옷자락 끝 관절의 프레임 간 최대 변위는 기존 90.6/29.8cm, 2번 3.6/1.2cm, 3번 3.5/1.2cm였다. 이는 대표 관절의 측정값이며 전체 메시의 충돌 검사는 별도로 남겼다.
- 원본 샘플 검사와 Play 비교 로그는 로컬 `Private/CheckProject/Logs/`에 보관했다. 검증 스크립트가 선택 메서드를 호출해 세 동작을 시험했고, 실제 키 입력과 열린 원래 Editor의 Play는 별도 확인이 필요하다.

## 2026-12-25 — 공개 저장소의 추적 범위 정리

- 구매 모델과 FBX, 관련 컨트롤러, 참고 이미지와 영상, 로컬 시험 파일을 Git에서 제외했다. 이미 스테이징된 애니메이션 파일도 인덱스에서 제외했다.
- 로컬 기본 씬 편집본에 구매 모델 참조가 있어 기존 커밋의 기본 씬을 유지했다. 공개 저장소에는 `Assets/Scripts/`의 코드와 해당 .meta, 문서 및 제외 규칙을 반영한다.

## 2026-12-25 — MotionReview 비교 시험

- Unity 6000.1.4f1 검증 사본에서 30fps로 네 모드와 세 동작을 실행했다. 같은 Calm 컨트롤러에서 IK를 끄고 켜도 걷기 36프레임의 이동 거리는 0.965m로 같았다. 대기 발목 간격은 46.0cm에서 19.0cm로, 왼손 앞뒤 이동 폭은 2.2cm에서 측정 정밀도상 0cm로 줄었다. 걷기 최대 왼쪽 무릎 굽힘은 86°에서 53°로, 왼손 이동 폭은 29cm에서 21cm로 줄었다.
- [ACCAD의 Female 1](https://accad.osu.edu/research/motion-lab/mocap-system-and-data)에서 대기 2개, 보행 2개, 회전 1개를 Humanoid로 변환했다. Stand와 Wait의 대기 발목 간격은 14.8cm와 16.5cm였다. Casual과 Natural의 최대 왼쪽 무릎 굽힘은 46.9°와 30.8°, 왼손 앞뒤 이동 폭은 34.2cm와 42.9cm였다. 36프레임에서 각각 1.091m와 1.172m를 이동했고 Turn은 178.1° 회전했다.
- 왼쪽 신발 주변 메시 최저점이 연속 두 프레임에서 바닥보다 2cm 이내일 때 왼쪽 발목의 평균 수평 변위를 측정했다. 기존 IK 끔 15.2mm, 전체 IK 1.6mm, Casual 22.9mm, Natural 12.8mm였다. 각각 27, 26, 8, 26개 구간이며 발 구르기도 포함하므로 실제 미끄러짐과 구분해야 한다.
- 사무실의 추가 카메라가 화면을 덮는 문제를 비교 씬에서 해결했다. 검증 사본의 Game 뷰에서 마우스로 원본, 동작, 시점과 다시 보기를 조작하고 클립 이름과 화면 변화를 확인했다. `Private/MotionReview.mp4`에서 새 후보의 큰 팔 움직임과 회전 중 머리카락 및 옷자락의 흔들림을 확인했다. 사용자 품질 평가는 대기 중이다.
- 검증 로그는 `Private/MotionTestProject/Logs/ReviewFixed.log`와 `GameReview5.log`에 있다. 원래 프로젝트에는 비교 씬, 클립, 컨트롤러와 코드를 반영했다. 열린 원래 Editor의 Play는 별도 확인이 필요하다.

## 이후 기록 형식

```markdown
## YYYY-MM-DD — 단계/기능

### 완료한 작업
-

### 검증 결과
- 시험:
- 실제 결과:

### 변경 사항 및 남은 문제
-

### Git
- 커밋: (실제로 생성된 SHA 또는 없음)
```
