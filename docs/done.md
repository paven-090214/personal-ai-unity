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
