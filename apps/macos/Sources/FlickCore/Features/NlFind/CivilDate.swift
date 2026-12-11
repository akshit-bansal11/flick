import Foundation

/// A calendar day with no time zone, so the phrase parser does the same arithmetic on every machine and in every
/// test (`NaiveDate` of the Windows parser).
public struct CivilDate: Equatable, Comparable, Hashable, Sendable {
    /// Year.
    public var year: Int
    /// Month, 1 to 12.
    public var month: Int
    /// Day of the month, from 1.
    public var day: Int

    /// The day `year`-`month`-`day`; the caller passes a real date.
    public init(_ year: Int, _ month: Int, _ day: Int) {
        self.year = year
        self.month = month
        self.day = day
    }

    /// The day `days` after 1970-01-01 (Howard Hinnant's `civil_from_days`).
    public init(days: Int) {
        let shifted = days + 719_468
        let era = (shifted >= 0 ? shifted : shifted - 146_096) / 146_097
        let dayOfEra = shifted - era * 146_097
        let yearOfEra = (dayOfEra - dayOfEra / 1460 + dayOfEra / 36524 - dayOfEra / 146_096) / 365
        let dayOfYear = dayOfEra - (365 * yearOfEra + yearOfEra / 4 - yearOfEra / 100)
        let monthIndex = (5 * dayOfYear + 2) / 153
        let month = monthIndex < 10 ? monthIndex + 3 : monthIndex - 9
        self.init(yearOfEra + era * 400 + (month <= 2 ? 1 : 0), month, dayOfYear - (153 * monthIndex + 2) / 5 + 1)
    }

    /// Days since 1970-01-01 (`days_from_civil`).
    public var days: Int {
        let shiftedYear = month <= 2 ? year - 1 : year
        let era = (shiftedYear >= 0 ? shiftedYear : shiftedYear - 399) / 400
        let yearOfEra = shiftedYear - era * 400
        let dayOfYear = (153 * (month + (month > 2 ? -3 : 9)) + 2) / 5 + day - 1
        let dayOfEra = yearOfEra * 365 + yearOfEra / 4 - yearOfEra / 100 + dayOfYear
        return era * 146_097 + dayOfEra - 719_468
    }

    /// Days since Monday: Monday is 0, Sunday is 6.
    public var weekday: Int {
        ((days + 3) % 7 + 7) % 7
    }

    /// The day `count` days later (earlier when negative).
    public func adding(days count: Int) -> CivilDate {
        CivilDate(days: days + count)
    }

    /// The last day of the month of `year` and `month`.
    public static func lastDay(year: Int, month: Int) -> CivilDate {
        let next = month == 12 ? CivilDate(year + 1, 1, 1) : CivilDate(year, month + 1, 1)
        return next.adding(days: -1)
    }

    /// Orders by day.
    public static func < (left: CivilDate, right: CivilDate) -> Bool {
        left.days < right.days
    }
}

/// An inclusive range of days.
public struct DateRange: Equatable, Sendable {
    /// First day.
    public var start: CivilDate
    /// Last day.
    public var end: CivilDate

    /// A range from `start` to `end`.
    public init(_ start: CivilDate, _ end: CivilDate) {
        self.start = start
        self.end = end
    }
}
