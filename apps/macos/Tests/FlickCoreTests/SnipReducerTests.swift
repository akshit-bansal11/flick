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

    private func started(_ mode: SnipMode = .copy) -> SnipState {
        SnipReducer.reduce(SnipState(), .start(mode: mode, screen: screen))
    }

    private func dragged(_ mode: SnipMode = .copy) -> SnipState {
        run(started(mode), [.down(SnipPoint(x: 100, y: 100)), .move(SnipPoint(x: 300, y: 250))])
    }

    private func fail(_ code: String, id: Int? = nil) -> SnipEvent {
        .fail(SnipError(code: code, message: ""), id: id)
    }

    func testStartsIdleOnTheEventsModeAndSize() {
        let s = started(.translate)
        XCTAssertEqual(s.phase, .idle)
        XCTAssertEqual(s.mode, .translate)
        XCTAssertEqual(s.screen, screen)
        XCTAssertNil(s.rect)
    }

    func testDragsASelectionAndWorksOnRelease() {
        let s = dragged()
        XCTAssertEqual(s.phase, .selecting)
        XCTAssertEqual(s.rect, SnipRect(x: 100, y: 100, w: 200, h: 150))
        let released = SnipReducer.reduce(s, .up)
        XCTAssertEqual(released.phase, .working)
        XCTAssertEqual(released.job, SnipJob(id: 1, mode: .copy, rect: s.rect, point: nil, force: false))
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

    func testCyclesModesWithTabAndBackWithShiftTab() {
        var s = started()
        for mode in [SnipMode.translate, .ask, .colour, .image, .copy] {
            s = SnipReducer.reduce(s, key("Tab"))
            XCTAssertEqual(s.mode, mode)
        }
        XCTAssertEqual(SnipReducer.reduce(started(), key("Tab", shift: true)).mode, .image)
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
        XCTAssertEqual(enter.job?.mode, .colour)
        XCTAssertEqual(enter.job?.point, s.point)
        XCTAssertEqual(SnipReducer.reduce(s, .down(SnipPoint(x: 7, y: 8))).job?.point, SnipPoint(x: 7, y: 8))
    }

    func testEntersColourModeWithACursorFromTab() {
        let s = SnipReducer.reduce(started(.ask), key("Tab"))
        XCTAssertEqual(s.mode, .colour)
        XCTAssertEqual(s.point, SnipPoint(x: 500, y: 300))
    }

    func testTakesAResultOnlyForTheCurrentJob() {
        let working = SnipReducer.reduce(started(), key("Enter"))
        XCTAssertEqual(SnipReducer.reduce(working, .done(id: 9, result: .copy(lines: 6))).phase, .working)
        let taken = SnipReducer.reduce(working, .done(id: 1, result: .copy(lines: 6)))
        XCTAssertEqual(taken.phase, .result)
        XCTAssertEqual(taken.result, .copy(lines: 6))
    }

    func testClosesOnEscFromEveryPhase() {
        let working = SnipReducer.reduce(started(), key("Enter"))
        let failed = SnipReducer.reduce(working, fail("ocr"))
        let done = SnipReducer.reduce(working, .done(id: 1, result: .image))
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
        let failed = run(started(.translate), [key("Enter"), fail("protected")])
        let again = SnipReducer.reduce(failed, .retry(force: true))
        XCTAssertEqual(again.phase, .working)
        XCTAssertNil(again.error)
        XCTAssertEqual(again.job, SnipJob(id: 2, mode: .translate, rect: failed.rect, point: nil, force: true))
        XCTAssertEqual(SnipReducer.reduce(started(), .retry(force: true)).phase, .idle)
    }

    func testAsksAboutAFinishedSnipAsANewJob() {
        let done = run(started(.translate), [key("Enter"), .done(id: 1, result: .image)])
        let asked = SnipReducer.reduce(done, .ask)
        XCTAssertEqual(asked.job?.id, 2)
        XCTAssertEqual(asked.job?.mode, .ask)
    }

    func testClosesFromTheCardsCloseButton() {
        XCTAssertTrue(SnipReducer.reduce(started(), .close).closing)
    }

    func testShowsACardForATranslationAResultOrAnErrorNotForAsk() {
        XCTAssertTrue(run(started(.translate), [key("Enter")]).showsCard)
        let copying = run(started(), [key("Enter")])
        XCTAssertFalse(copying.showsCard)
        let done = SnipReducer.reduce(copying, .done(id: 1, result: .image))
        XCTAssertTrue(done.showsCard)
        XCTAssertFalse(done.closing)
        let asked = SnipReducer.reduce(copying, .done(id: 1, result: .asked))
        XCTAssertFalse(asked.showsCard)
        XCTAssertTrue(asked.closing)
        XCTAssertTrue(SnipReducer.reduce(copying, fail("ocr")).showsCard)
    }

    func testGoesBackToIdleOnAgainKeepingTheMode() {
        let failed = run(started(.translate), [key("Enter"), fail("no_text")])
        let s = SnipReducer.reduce(failed, .again)
        XCTAssertEqual(s.phase, .idle)
        XCTAssertEqual(s.mode, .translate)
        XCTAssertNil(s.rect)
        XCTAssertNil(s.error)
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
        XCTAssertTrue(SnipError.modeDisabled.message.contains("Turn on Ask in Settings"))
        XCTAssertNil(SnipError.permission.fix)
    }

    func testMessagesHaveNoEmDashOrFillerWord() {
        let all: [SnipError] = [
            .noText, .protectedVideo, .noProvider, .offline, .permission, .secretBlocked, .unchecked, .modeDisabled,
        ]
        for error in all {
            let lower = error.message.lowercased()
            XCTAssertFalse(lower.contains("\u{2014}") || lower.contains(" just ") || lower.contains("simply"))
        }
    }

    func testTranslationCardCopiesNaturalOnEnterThenOffersTheRest() {
        var t = SnipTranslated()
        t.strict = "Lit"
        t.conversational = "Nat"
        t.provider = "anthropic"
        t.model = "m1"
        let done = run(started(.translate), [key("Enter"), .done(id: 1, result: .translate(t))])
        let actions = SnipCard.actions(done)
        XCTAssertEqual(actions.first, .copy(label: "Copy natural", text: "Nat"))
        XCTAssertEqual(actions.map(\.label).dropFirst(), ["Copy literal", "Copy image", "Save PNG", "Ask about this"])
        XCTAssertEqual(SnipCard.title(done), "Translation")
        XCTAssertEqual(SnipCard.disclosure(t), "AI generated \u{00B7} anthropic \u{00B7} m1")
        XCTAssertNil(SnipCard.toast(done))
    }

    func testColourCardAndToasts() {
        let pick = SnipColourPick(r: 255, g: 0, b: 0)
        let picked = run(started(.colour), [key("Enter"), .done(id: 1, result: .colour(pick))])
        XCTAssertEqual(SnipCard.title(picked), "Picked #FF0000")
        XCTAssertEqual(SnipCard.actions(picked).map(\.label), ["Copy hex", "Copy rgb", "Copy oklch"])
        let copied = run(started(), [key("Enter"), .done(id: 1, result: .copy(lines: 1))])
        XCTAssertEqual(SnipCard.toast(copied), "Copied 1 line.")
        let many = run(started(), [key("Enter"), .done(id: 1, result: .copy(lines: 3))])
        XCTAssertEqual(SnipCard.toast(many), "Copied 3 lines.")
        let failed = run(started(), [key("Enter"), .fail(.noText, id: 1)])
        XCTAssertEqual(SnipCard.actions(failed), [.fix(.again)])
        XCTAssertEqual(SnipCard.title(failed), "Snip did not finish")
    }

    func testAskAboutASnipSendsItsImageWithTheQuestion() {
        let image = PngImage(base64: "iVBO")
        let request = AskService.request(
            "Explain this", attachment: SnipTranslate.block("hola"), effort: nil, maxTokens: 64, images: [image])
        XCTAssertEqual(request.messages.first?.content, "Explain this\n\n<snip>\nhola\n</snip>")
        XCTAssertEqual(request.messages.first?.images, [image])
        XCTAssertEqual(AskQuestion(token: 1, text: "why").images, [])
    }

    func testProviderErrorsKeepTheirReason() {
        let error = SnipError.hub(code: "provider_error", message: "server returned HTTP 429", lastReason: nil)
        XCTAssertEqual(error.message, "server returned HTTP 429")
        XCTAssertNil(error.fix)
    }
}
