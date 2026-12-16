import XCTest

@testable import FlickCore

/// `apps/desktop/src/snip/reducer.test.ts` and `copy.test.ts`, ported; Option is the fine step on the Mac.
final class SnipReducerTests: XCTestCase {
    private let screen = SnipSize(w: 1000, h: 600)

    private func run(_ s: SnipState, _ events: [SnipEvent]) -> SnipState {
        events.reduce(s, SnipReducer.reduce)
    }

    private func key(_ name: String, option: Bool = false, shift: Bool = false) -> SnipEvent {
        .key(KeyInput(name, option: option, shift: shift))
    }

    private func started(_ fn: SnipFn = .text) -> SnipState {
        SnipReducer.reduce(SnipState(), .start(fn: fn, screen: screen))
    }

    private func dragged(_ fn: SnipFn = .text) -> SnipState {
        run(started(fn), [.down(SnipPoint(x: 100, y: 100)), .move(SnipPoint(x: 300, y: 250))])
    }

    private func fail(_ code: String, id: Int? = nil) -> SnipEvent {
        .fail(SnipError(code: code, message: ""), id: id)
    }

    func testStartsIdleOnTheEventsFunctionAndSize() {
        let s = started(.colour)
        XCTAssertEqual(s.phase, .idle)
        XCTAssertEqual(s.fn, .colour)
        XCTAssertEqual(s.screen, screen)
        XCTAssertNil(s.rect)
    }

    func testDragsASelectionAndWorksOnRelease() {
        let s = dragged()
        XCTAssertEqual(s.phase, .selecting)
        XCTAssertEqual(s.rect, SnipRect(x: 100, y: 100, w: 200, h: 150))
        let released = SnipReducer.reduce(s, .up)
        XCTAssertEqual(released.phase, .working)
        let job = SnipJob(id: 1, fn: .text, rect: s.rect, point: nil, colourFormat: "hex", force: false)
        XCTAssertEqual(released.job, job)
    }

    func testDragsUpAndLeftAndKeepsTheRectangleOnTheScreen() {
        let s = run(started(), [.down(SnipPoint(x: 50, y: 50)), .move(SnipPoint(x: -40, y: -10))])
        XCTAssertEqual(s.rect, SnipRect(x: 0, y: 0, w: 50, h: 50))
    }

    func testIgnoresASelectionUnder4By4() {
        let s = run(started(), [.down(SnipPoint(x: 10, y: 10)), .move(SnipPoint(x: 13, y: 40)), .up])
        XCTAssertEqual(s.phase, .idle)
        XCTAssertNil(s.rect)
        XCTAssertNil(s.job)
    }

    func testSnipsACentredHalfScreenOnEnterWithNoDrag() {
        let s = SnipReducer.reduce(started(), key("Enter"))
        XCTAssertEqual(s.phase, .working)
        XCTAssertEqual(s.job?.rect, SnipRect(x: 250, y: 150, w: 500, h: 300))
    }

    func testMoves8OrOneWithOption() {
        XCTAssertEqual(SnipReducer.reduce(started(), key("Right")).rect?.x, 258)
        let fine = SnipReducer.reduce(started(), key("Up", option: true)).rect
        XCTAssertEqual(fine?.x, 250)
        XCTAssertEqual(fine?.y, 149)
        XCTAssertEqual(SnipReducer.reduce(started(), key("Down")).phase, .selecting)
    }

    func testResizesWithShiftBetween4AndTheScreen() {
        let grown = run(started(), Array(repeating: key("Right", shift: true), count: 80))
        XCTAssertEqual(grown.rect?.x, 250)
        XCTAssertEqual(grown.rect?.w, 750)
        let shrunk = run(started(), Array(repeating: key("Up", shift: true), count: 80))
        XCTAssertEqual(shrunk.rect?.y, 150)
        XCTAssertEqual(shrunk.rect?.h, 4)
    }

    func testKeepsAMovedRectangleWhole() {
        let s = run(started(), Array(repeating: key("Left"), count: 200))
        XCTAssertEqual(s.rect?.x, 0)
        XCTAssertEqual(s.rect?.w, 500)
        let t = run(started(), Array(repeating: key("Down"), count: 200))
        XCTAssertEqual(t.rect?.y, 300)
        XCTAssertEqual(t.rect?.h, 300)
    }

    func testPicksAColourByHoverArrowsEnterOrClick() {
        let s = started(.colour)
        XCTAssertEqual(s.point, SnipPoint(x: 500, y: 300))
        XCTAssertEqual(SnipReducer.reduce(s, .move(SnipPoint(x: 20, y: 30))).point, SnipPoint(x: 20, y: 30))
        XCTAssertEqual(SnipReducer.reduce(s, key("Left")).point, SnipPoint(x: 492, y: 300))
        XCTAssertEqual(SnipReducer.reduce(s, key("Left", option: true)).point, SnipPoint(x: 499, y: 300))
        XCTAssertEqual(SnipReducer.reduce(s, .move(SnipPoint(x: 5000, y: -3))).point, SnipPoint(x: 999, y: 0))
        let enter = SnipReducer.reduce(s, key("Enter"))
        XCTAssertEqual(enter.phase, .working)
        XCTAssertEqual(enter.job?.fn, .colour)
        XCTAssertEqual(enter.job?.point, s.point)
        XCTAssertEqual(SnipReducer.reduce(s, .down(SnipPoint(x: 7, y: 8))).job?.point, SnipPoint(x: 7, y: 8))
    }

    func testTakesAResultOnlyForTheCurrentJob() {
        let working = SnipReducer.reduce(started(), key("Enter"))
        XCTAssertEqual(SnipReducer.reduce(working, .done(id: 9, result: .text(lines: 6))).phase, .working)
        let taken = SnipReducer.reduce(working, .done(id: 1, result: .text(lines: 6)))
        XCTAssertEqual(taken.phase, .result)
        XCTAssertEqual(taken.result, .text(lines: 6))
    }

    func testClosesOnEscFromEveryPhase() {
        let working = SnipReducer.reduce(started(), key("Enter"))
        let failed = SnipReducer.reduce(working, fail("ocr"))
        let done = SnipReducer.reduce(working, .done(id: 1, result: .text(lines: 1)))
        for s in [started(), dragged(), working, done, failed] {
            XCTAssertTrue(SnipReducer.reduce(s, key("Esc")).closing)
        }
    }

    func testIgnoresKeysWhileWorkingExceptEsc() {
        let working = SnipReducer.reduce(started(), key("Enter"))
        for name in ["Tab", "Left", "Enter"] {
            XCTAssertEqual(SnipReducer.reduce(working, key(name)), working)
        }
    }

    func testMapsAFailureToTheErrorPhaseAndIgnoresACancelledOne() {
        let working = SnipReducer.reduce(started(), key("Enter"))
        let failed = SnipReducer.reduce(working, fail("protected"))
        XCTAssertEqual(failed.phase, .error)
        XCTAssertEqual(failed.error?.fix, .force)
        XCTAssertEqual(SnipReducer.reduce(working, fail("cancelled")), working)
        XCTAssertEqual(SnipReducer.reduce(working, fail("ocr", id: 7)), working)
    }

    func testShowsACaptureErrorThatArrivesBeforeAnySelection() {
        let s = SnipReducer.reduce(started(), .fail(.permission, id: nil))
        XCTAssertEqual(s.phase, .error)
        XCTAssertNil(s.rect)
        XCTAssertTrue(s.error?.message.contains("Screen Recording") ?? false)
        XCTAssertNil(s.error?.fix)
    }

    func testRetriesWithForceAsANewJob() {
        let failed = run(started(), [key("Enter"), fail("protected")])
        let again = SnipReducer.reduce(failed, .retry(force: true))
        XCTAssertEqual(again.phase, .working)
        XCTAssertNil(again.error)
        let job = SnipJob(id: 2, fn: .text, rect: failed.rect, point: nil, colourFormat: "hex", force: true)
        XCTAssertEqual(again.job, job)
        XCTAssertEqual(SnipReducer.reduce(started(), .retry(force: true)).phase, .idle)
    }

    func testClosesFromTheCardsCloseButton() {
        XCTAssertTrue(SnipReducer.reduce(started(), .close).closing)
    }

    func testShowsACardForAResultOrAnErrorNotWhileWorking() {
        let copying = run(started(), [key("Enter")])
        XCTAssertFalse(copying.showsCard)
        let done = SnipReducer.reduce(copying, .done(id: 1, result: .text(lines: 2)))
        XCTAssertTrue(done.showsCard)
        XCTAssertFalse(done.closing)
        XCTAssertTrue(SnipReducer.reduce(copying, fail("ocr")).showsCard)
    }

    func testGoesBackToIdleOnAgainKeepingTheFunction() {
        let failed = run(started(), [key("Enter"), fail("no_text")])
        let s = SnipReducer.reduce(failed, .again)
        XCTAssertEqual(s.phase, .idle)
        XCTAssertEqual(s.fn, .text)
        XCTAssertNil(s.rect)
        XCTAssertNil(s.error)
    }

    // MARK: areas

    private let windows = [SnipRect(x: 100, y: 100, w: 200, h: 100), SnipRect(x: 0, y: 0, w: 1000, h: 600)]

    private func started(_ fn: SnipFn, area: SnipArea, format: String = "hex") -> SnipState {
        SnipReducer.reduce(
            SnipState(), .start(fn: fn, screen: screen, area: area, windows: windows, colourFormat: format))
    }

    func testTabSwitchesBetweenRectangleAndWindowButNotForColour() {
        let s = dragged()
        let window = SnipReducer.reduce(s, key("Tab"))
        XCTAssertEqual(window.area, .window)
        XCTAssertEqual(window.phase, .idle)
        XCTAssertNil(window.rect)
        XCTAssertEqual(SnipReducer.reduce(window, key("Tab")).area, .rectangle)
        XCTAssertEqual(SnipReducer.reduce(started(.colour), key("Tab")), started(.colour))
        XCTAssertEqual(started(.colour, area: .window).area, .rectangle)
    }

    func testWindowAreaHoversAndPicksTheFrontmostWindow() {
        let s = started(.shot, area: .window)
        XCTAssertEqual(SnipReducer.reduce(s, key("Enter")), s)
        let hovered = SnipReducer.reduce(s, .move(SnipPoint(x: 150, y: 150)))
        XCTAssertEqual(hovered.hover, 0)
        XCTAssertEqual(SnipReducer.reduce(s, .move(SnipPoint(x: 500, y: 500))).hover, 1)
        let entered = SnipReducer.reduce(hovered, key("Enter"))
        XCTAssertEqual(entered.phase, .working)
        XCTAssertEqual(entered.job?.rect, windows[0])
        XCTAssertEqual(SnipReducer.reduce(s, .down(SnipPoint(x: 900, y: 10))).job?.rect, windows[1])
        // Arrows do nothing in the window area.
        XCTAssertEqual(SnipReducer.reduce(s, key("Left")), s)
    }

    func testScreenAreaTakesTheWholeDisplayOnEnterOrClick() {
        let s = started(.text, area: .screen)
        let whole = SnipRect(x: 0, y: 0, w: 1000, h: 600)
        XCTAssertEqual(SnipReducer.reduce(s, key("Enter")).job?.rect, whole)
        XCTAssertEqual(SnipReducer.reduce(s, .down(SnipPoint(x: 3, y: 4))).job?.rect, whole)
    }

    func testTheColourJobCarriesTheFormat() {
        let s = SnipReducer.reduce(started(.colour, area: .rectangle, format: "oklch"), key("Enter"))
        XCTAssertEqual(s.job?.colourFormat, "oklch")
        XCTAssertNil(s.job?.rect)
    }

    func testHintsFollowTheFunctionAndArea() {
        XCTAssertEqual(
            SnipCard.hint(.text, .rectangle),
            "Drag to select \u{00B7} Arrows move \u{00B7} Shift+Arrows resize \u{00B7} Enter snips \u{00B7} Tab: window"
                + " \u{00B7} Esc cancels")
        XCTAssertEqual(
            SnipCard.hint(.shot, .window),
            "Point at a window \u{00B7} Click or Enter snips it \u{00B7} Tab: rectangle \u{00B7} Esc cancels")
        XCTAssertEqual(SnipCard.hint(.shot, .screen), "Enter snips the whole screen \u{00B7} Esc cancels")
        XCTAssertTrue(SnipCard.hint(.colour, .window).hasPrefix("Move to a pixel"))
    }

    func testColourTextPerFormatFollowsTheVectors() throws {
        let rows = try Vectors.rows("snip.txt").filter { $0.first == "C" }
        XCTAssertFalse(rows.isEmpty)
        for row in rows {
            let rgb = row[2].split(separator: " ").compactMap { UInt8($0) }
            let pick = SnipColourPick(r: rgb[0], g: rgb[1], b: rgb[2])
            XCTAssertEqual(pick.text(row[1]), row[3], row.joined(separator: " | "))
        }
    }

    // MARK: card

    func testEachErrorOffersTheFixItNeeds() {
        XCTAssertEqual(SnipError.protectedVideo.fix, .force)
        XCTAssertEqual(SnipError.protectedVideo.fix?.label, "Send anyway")
        XCTAssertEqual(SnipError.noProvider.fix, .provider)
        XCTAssertEqual(SnipError.noText.fix?.label, "Snip again")
        XCTAssertEqual(SnipError.offline.fix, .retry)
        XCTAssertEqual(SnipError.secretBlocked.fix, .again)
        XCTAssertEqual(SnipError.unchecked.fix, .force)
        XCTAssertNil(SnipError.permission.fix)
    }

    func testMessagesHaveNoEmDashOrFillerWord() {
        let all: [SnipError] = [
            .noText, .protectedVideo, .noProvider, .offline, .permission, .secretBlocked, .unchecked,
        ]
        for error in all {
            let lower = error.message.lowercased()
            XCTAssertFalse(lower.contains("\u{2014}") || lower.contains(" just ") || lower.contains("simply"))
        }
    }

    func testToastsForEachFunctionAndTheErrorCard() {
        let pick = SnipColourPick(r: 255, g: 0, b: 0)
        let picked = run(started(.colour), [key("Enter"), .done(id: 1, result: .colour(pick, text: "rgb(255, 0, 0)"))])
        XCTAssertEqual(SnipCard.toast(picked), "Copied rgb(255, 0, 0)")
        XCTAssertEqual(SnipCard.actions(picked), [])
        let shot = run(started(.shot), [key("Enter"), .done(id: 1, result: .shot(path: "/a/b/shot-x.jpg"))])
        XCTAssertEqual(SnipCard.toast(shot), "Screenshot copied and saved: shot-x.jpg")
        let copied = run(started(), [key("Enter"), .done(id: 1, result: .text(lines: 1))])
        XCTAssertEqual(SnipCard.toast(copied), "Copied 1 line.")
        let many = run(started(), [key("Enter"), .done(id: 1, result: .text(lines: 3))])
        XCTAssertEqual(SnipCard.toast(many), "Copied 3 lines.")
        let failed = run(started(), [key("Enter"), .fail(.noText, id: 1)])
        XCTAssertEqual(SnipCard.actions(failed), [.fix(.again)])
        XCTAssertEqual(SnipCard.title(failed), "Snip did not finish")
    }

    func testAskSendsNoImage() {
        let request = AskService.request("Explain this", attachment: "hola", effort: nil, maxTokens: 64)
        XCTAssertEqual(request.messages.first?.content, "Explain this\n\nhola")
        XCTAssertEqual(request.messages.first?.images, [])
    }

    func testProviderErrorsKeepTheirReason() {
        let error = SnipError.hub(code: "provider_error", message: "server returned HTTP 429", lastReason: nil)
        XCTAssertEqual(error.message, "server returned HTTP 429")
        XCTAssertEqual(error.fix, .providers)
        XCTAssertEqual(error.fix?.label, "Open Providers")
    }

    // MARK: AI cards

    func testAiWorkingStateShowsCardWithModelName() {
        let working = SnipReducer.reduce(started(.aiText), key("Enter"))
        XCTAssertTrue(working.showsCard)
        XCTAssertTrue(SnipCard.isAi(working))
        XCTAssertEqual(SnipCard.title(working), "Text to AI")
        XCTAssertEqual(SnipCard.doing(.aiText), "Reading the text\u{2026}")
        XCTAssertEqual(SnipCard.doing(.aiShot), "Sending the image\u{2026}")
        XCTAssertEqual(SnipCard.waiting(model: nil), "Waiting for the answer\u{2026}")

        let stale = SnipReducer.reduce(working, .aiModel(id: 99, model: "other/m"))
        XCTAssertNil(stale.aiModel)
        let named = SnipReducer.reduce(working, .aiModel(id: 1, model: "ollama/llama3"))
        XCTAssertEqual(named.aiModel, "ollama/llama3")
        XCTAssertEqual(SnipCard.waiting(model: named.aiModel), "Waiting for ollama/llama3\u{2026}")
    }

    func testAiShotScreenAreaStartsImmediately() {
        let s = started(.aiShot, area: .screen)
        XCTAssertEqual(s.phase, .working)
        XCTAssertTrue(s.showsCard)
        XCTAssertEqual(s.job?.fn, .aiShot)
        XCTAssertEqual(s.job?.rect, SnipRect(x: 0, y: 0, w: screen.w, h: screen.h))
    }

    func testAiDoneShowsResultCardAndDisclosure() {
        let working = run(started(.aiShot), [key("Enter"), .aiModel(id: 1, model: "openai/gpt-5")])
        let answer = SnipAiResult(
            thumbnail: "data:image/png;base64,QUJD", result: "**Bonjour**", provider: "openai", model: "gpt-5",
            auto: true)
        let done = SnipReducer.reduce(working, .done(id: 1, result: .ai(answer)))
        XCTAssertEqual(done.phase, .result)
        XCTAssertTrue(done.showsCard)
        XCTAssertNil(done.aiModel)
        XCTAssertNil(SnipCard.toast(done))
        XCTAssertTrue(SnipCard.isAi(done))
        XCTAssertEqual(SnipCard.title(done), "Screenshot to AI")
        XCTAssertEqual(SnipCard.actions(done), [.copyResult])
        XCTAssertEqual(SnipCardAction.copyResult.label, "Copy result")
        XCTAssertEqual(answer.disclosure, "AI generated \u{00B7} openai \u{00B7} gpt-5")
        XCTAssertEqual(SnipAiResult(provider: "ollama").disclosure, "AI generated \u{00B7} ollama")
    }

    func testAnnouncementSpeaksTheAnswerAndTheError() {
        let working = run(started(.aiShot), [key("Enter")])
        XCTAssertNil(SnipCard.announcement(working))
        let answer = SnipAiResult(result: "Bonjour", provider: "openai", model: "gpt-5")
        let done = SnipReducer.reduce(working, .done(id: 1, result: .ai(answer)))
        XCTAssertEqual(SnipCard.announcement(done), "Bonjour. AI generated \u{00B7} openai \u{00B7} gpt-5")
        let failed = SnipReducer.reduce(working, .fail(.copyFailed, id: 1))
        XCTAssertEqual(SnipCard.announcement(failed), SnipError.copyFailed.message)
        let copied = run(started(), [key("Enter"), .done(id: 1, result: .text(lines: 1))])
        XCTAssertEqual(SnipCard.announcement(copied), "Copied 1 line.")
    }

    func testAiErrorFixesAndRetryWithForce() {
        let noModel = SnipError.noModel("images")
        XCTAssertEqual(noModel.fix, .models)
        XCTAssertEqual(noModel.fix?.label, "Open Models")

        let failed = run(started(.aiShot), [key("Enter"), .aiModel(id: 1, model: "p/m"), fail("protected", id: 1)])
        XCTAssertEqual(failed.phase, .error)
        XCTAssertFalse(SnipCard.isAi(failed))
        XCTAssertNil(failed.aiModel)
        XCTAssertEqual(SnipCard.title(failed), "Snip did not finish")
        XCTAssertEqual(SnipCard.actions(failed), [.fix(.force)])

        let retried = SnipReducer.reduce(failed, .retry(force: true))
        XCTAssertEqual(retried.phase, .working)
        XCTAssertEqual(retried.job?.id, 2)
        XCTAssertEqual(retried.job?.force, true)
        XCTAssertNil(retried.aiModel)

        let unchecked = run(started(.aiShot), [key("Enter"), fail("unchecked", id: 1)])
        XCTAssertEqual(SnipCard.actions(unchecked), [.fix(.force)])
        XCTAssertEqual(SnipCard.accessibilityLabel(.aiText), "Text to AI: choose an area or a window")
        XCTAssertEqual(SnipCard.accessibilityLabel(.aiShot), "Screenshot to AI: choose an area or a window")
    }

    // MARK: record

    func testRecordJobsForRectangleWindowAndScreen() {
        let rect = run(
            started(.record, area: .rectangle),
            [.down(SnipPoint(x: 100, y: 100)), .move(SnipPoint(x: 300, y: 250)), .up])
        XCTAssertEqual(rect.phase, .working)
        XCTAssertEqual(rect.job?.fn, .record)
        XCTAssertEqual(rect.job?.rect, SnipRect(x: 100, y: 100, w: 200, h: 150))
        XCTAssertNil(rect.job?.window)

        let window = run(started(.record, area: .window), [.move(SnipPoint(x: 150, y: 150)), key("Enter")])
        XCTAssertEqual(window.phase, .working)
        XCTAssertEqual(window.job?.fn, .record)
        XCTAssertEqual(window.job?.rect, windows[0])
        XCTAssertEqual(window.job?.window, 0)

        let full = SnipReducer.reduce(started(.record, area: .screen), key("Enter"))
        XCTAssertEqual(full.phase, .working)
        XCTAssertEqual(full.job?.fn, .record)
        XCTAssertEqual(full.job?.rect, SnipRect(x: 0, y: 0, w: screen.w, h: screen.h))
        XCTAssertNil(full.job?.window)
    }

    func testRecordClosesOverlayWithNoCardAfterStart() {
        let working = SnipReducer.reduce(started(.record, area: .rectangle), key("Enter"))
        let done = SnipReducer.reduce(working, .done(id: 1, result: .record))
        XCTAssertTrue(done.closing)
        XCTAssertNil(SnipCard.toast(done))
    }

    func testRecordStartErrorShowsItsCardAndHintsNameStart() {
        let working = SnipReducer.reduce(started(.record, area: .rectangle), key("Enter"))
        let failure = RecordingState.snipError(.noAudioDevice("microphone"))
        let failed = SnipReducer.reduce(working, .fail(failure, id: 1))
        XCTAssertEqual(failed.phase, .error)
        XCTAssertTrue(failed.showsCard)
        XCTAssertFalse(failed.closing)
        XCTAssertEqual(failed.error?.message, "No microphone found. Connect one or choose another sound option.")
        XCTAssertNil(failed.error?.fix)
        XCTAssertTrue(SnipCard.hint(.record, .rectangle).hasPrefix("Recording starts when you choose the area"))
        XCTAssertTrue(SnipCard.hint(.record, .window).hasPrefix("Recording starts when you choose the area"))
        XCTAssertTrue(SnipCard.hint(.record, .screen).hasPrefix("Recording starts when you choose the area"))
        XCTAssertEqual(SnipCard.accessibilityLabel(.record), "Record: choose an area or a window")
    }

    // MARK: Recording to AI

    func testVideoCardTracksStagesDoneErrorAndIgnoresRetry() {
        let file = RecordedFile(path: "/tmp/rec-20261216-093000.mp4", durationMs: 12_000, bytes: 1_500_000)
        let reading = SnipReducer.reduce(SnipState(), .video(file, screen: screen))
        XCTAssertEqual(reading.phase, .working)
        XCTAssertTrue(reading.showsCard)
        XCTAssertTrue(SnipCard.isAi(reading))
        XCTAssertEqual(reading.video, file)
        XCTAssertEqual(reading.videoStage, .reading)
        XCTAssertEqual(SnipCard.title(reading), "Recording to AI")
        XCTAssertEqual(SnipCard.waiting(model: nil, stage: reading.videoStage), "Reading the recording\u{2026}")
        XCTAssertEqual(SnipCard.actions(reading), [])

        let staleStage = SnipReducer.reduce(reading, .videoStage(id: 99, .sending))
        XCTAssertEqual(staleStage.videoStage, .reading)
        let sending = run(reading, [.videoStage(id: 1, .sending), .aiModel(id: 1, model: "google/gemini")])
        XCTAssertEqual(sending.videoStage, .sending)
        XCTAssertEqual(
            SnipCard.waiting(model: sending.aiModel, stage: sending.videoStage),
            "Sending the recording to google/gemini\u{2026}")
        XCTAssertEqual(
            SnipCard.waiting(model: nil, stage: .sending), "Sending the recording to your model\u{2026}")

        let answer = SnipAiResult(result: "A screen recording.", provider: "google", model: "gemini", auto: true)
        let done = SnipReducer.reduce(sending, .done(id: 1, result: .ai(answer)))
        XCTAssertEqual(done.phase, .result)
        XCTAssertEqual(done.video, file)
        XCTAssertNil(done.videoStage)
        XCTAssertEqual(SnipCard.actions(done), [.copyResult])

        let noModel = SnipReducer.reduce(reading, .fail(.noModel("video"), id: 1))
        XCTAssertEqual(noModel.phase, .error)
        XCTAssertEqual(SnipCard.actions(noModel), [.fix(.models)])
        XCTAssertEqual(SnipReducer.reduce(noModel, .retry(force: true)), noModel)

        let provider = SnipReducer.reduce(reading, .fail(SnipError(code: "provider", message: "HTTP 500"), id: 1))
        XCTAssertEqual(SnipCard.actions(provider), [.fix(.providers)])

        let offline = SnipReducer.reduce(reading, .fail(.offline, id: 1))
        XCTAssertEqual(SnipCard.actions(offline), [])

        let tooLarge = SnipReducer.reduce(reading, .fail(.tooLarge(file.path), id: 1))
        XCTAssertEqual(SnipCard.actions(tooLarge), [])

        XCTAssertTrue(SnipReducer.reduce(reading, key("Esc")).closing)
        XCTAssertTrue(SnipCard.hint(.aiVideo, .rectangle).hasPrefix("Recording starts when you choose the area"))
        XCTAssertEqual(SnipCard.accessibilityLabel(.aiVideo), "Recording to AI: choose an area or a window")
    }
}
