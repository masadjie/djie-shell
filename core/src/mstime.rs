//! Tampilan tanggal & waktu SQL Server (tiberius tanpa fitur chrono), sama seperti SSMS:
//! `datetime` → `2026-07-28 14:36:56.197`, `date` → `2026-12-09`, `time(7)` → `14:36:56.1234567`,
//! `datetimeoffset` → `2026-12-09 20:50:01.0000000 +07:00`.

use tiberius::time::{Date, DateTime, DateTime2, DateTimeOffset, SmallDateTime, Time};

/// Hari dari 1970-01-01 ke 0001-01-01 (epoch `date`/`datetime2`).
const DAYS_0001_TO_1970: i64 = 719_162;
/// Hari dari 1970-01-01 ke 1900-01-01 (epoch `datetime`/`smalldatetime`).
const DAYS_1900_TO_1970: i64 = 25_567;

/// Tanggal kalender dari jumlah hari sejak 1970-01-01 (algoritme civil_from_days, Howard Hinnant).
fn civil(days_since_1970: i64) -> (i64, u32, u32) {
    let z = days_since_1970 + 719_468;
    let era = z.div_euclid(146_097);
    let doe = z.rem_euclid(146_097);
    let yoe = (doe - doe / 1460 + doe / 36_524 - doe / 146_096) / 365;
    let doy = doe - (365 * yoe + yoe / 4 - yoe / 100);
    let mp = (5 * doy + 2) / 153;
    let d = (doy - (153 * mp + 2) / 5 + 1) as u32;
    let m = if mp < 10 { mp + 3 } else { mp - 9 } as u32;
    let y = yoe + era * 400 + i64::from(m <= 2);
    (y, m, d)
}

fn ymd(days_since_1970: i64) -> String {
    let (y, m, d) = civil(days_since_1970);
    format!("{y:04}-{m:02}-{d:02}")
}

/// `HH:MM:SS[.fraksi]` dari jumlah satuan 10^-scale detik sejak tengah malam.
fn hms(increments: u64, scale: u8) -> String {
    let scale = scale.min(9);
    let per_sec = 10u64.pow(scale as u32);
    let secs = increments / per_sec;
    let frac = increments % per_sec;
    let base = format!("{:02}:{:02}:{:02}", secs / 3600, secs / 60 % 60, secs % 60);
    if scale == 0 { base } else { format!("{base}.{frac:0width$}", width = scale as usize) }
}

/// `datetime`: hari sejak 1900-01-01 + 1/300 detik → `YYYY-MM-DD HH:MM:SS.mmm`.
pub(crate) fn datetime(v: DateTime) -> String {
    let frag = v.seconds_fragments() as u64;
    let secs = frag / 300;
    // Pembulatan SSMS: .000 .003 .007
    let ms = (frag % 300 * 10 + 1) / 3;
    let date = ymd(v.days() as i64 - DAYS_1900_TO_1970);
    format!("{date} {:02}:{:02}:{:02}.{ms:03}", secs / 3600, secs / 60 % 60, secs % 60)
}

/// `smalldatetime`: hari sejak 1900-01-01 + menit sejak tengah malam → `YYYY-MM-DD HH:MM:00`.
pub(crate) fn smalldatetime(v: SmallDateTime) -> String {
    let mins = v.seconds_fragments() as u32;
    format!("{} {:02}:{:02}:00", ymd(v.days() as i64 - DAYS_1900_TO_1970), mins / 60, mins % 60)
}

/// `date`: hari sejak 0001-01-01 → `YYYY-MM-DD`.
pub(crate) fn date(v: Date) -> String {
    ymd(v.days() as i64 - DAYS_0001_TO_1970)
}

/// `time(n)` → `HH:MM:SS.fraksi` (n digit).
pub(crate) fn time(v: Time) -> String {
    hms(v.increments(), v.scale())
}

/// `datetime2(n)` → `YYYY-MM-DD HH:MM:SS.fraksi`.
pub(crate) fn datetime2(v: DateTime2) -> String {
    format!("{} {}", date(v.date()), time(v.time()))
}

/// `datetimeoffset(n)`: nilai di kawat dalam UTC; tampilkan waktu lokal (UTC + offset) diikuti offset-nya.
pub(crate) fn datetimeoffset(v: DateTimeOffset) -> String {
    let dt = v.datetime2();
    let t = dt.time();
    let scale = t.scale().min(9);
    let per_sec = 10i128.pow(scale as u32);
    let per_day = 86_400 * per_sec;
    let offset = v.offset() as i128;
    let total = dt.date().days() as i128 * per_day + t.increments() as i128 + offset * 60 * per_sec;
    let days = total.div_euclid(per_day);
    let inc = total.rem_euclid(per_day) as u64;
    let sign = if offset < 0 { '-' } else { '+' };
    let off = offset.unsigned_abs();
    format!("{} {} {sign}{:02}:{:02}", ymd(days as i64 - DAYS_0001_TO_1970), hms(inc, scale), off / 60, off % 60)
}

#[cfg(test)]
mod tests {
    use super::*;

    const fn frag(h: u32, m: u32, s: u32, f: u32) -> u32 {
        (h * 3600 + m * 60 + s) * 300 + f
    }

    #[test]
    fn datetime_like_ssms() {
        assert_eq!(datetime(DateTime::new(46229, frag(14, 36, 56, 59))), "2026-07-28 14:36:56.197");
        assert_eq!(datetime(DateTime::new(46363, 0)), "2026-12-09 00:00:00.000");
        assert_eq!(datetime(DateTime::new(0, 1)), "1900-01-01 00:00:00.003");
        assert_eq!(datetime(DateTime::new(0, 2)), "1900-01-01 00:00:00.007");
        assert_eq!(datetime(DateTime::new(0, frag(23, 59, 59, 299))), "1900-01-01 23:59:59.997");
        // 1753-01-01: batas bawah datetime
        assert_eq!(datetime(DateTime::new(-53690, 0)), "1753-01-01 00:00:00.000");
    }

    #[test]
    fn smalldatetime_minutes() {
        assert_eq!(smalldatetime(SmallDateTime::new(46363, 14 * 60 + 37)), "2026-12-09 14:37:00");
    }

    #[test]
    fn date_since_year_one() {
        assert_eq!(date(Date::new(739958)), "2026-12-09");
        assert_eq!(date(Date::new(0)), "0001-01-01");
        assert_eq!(date(Date::new(1)), "0001-01-02");
        assert_eq!(date(Date::new(3_652_058)), "9999-12-31");
    }

    #[test]
    fn time_and_datetime2_scale() {
        let t = Time::new((14 * 3600 + 36 * 60 + 56) * 10_000_000 + 1_234_567, 7);
        assert_eq!(time(t), "14:36:56.1234567");
        assert_eq!(time(Time::new(3600 * 1000 + 5, 3)), "01:00:00.005");
        assert_eq!(time(Time::new(59, 0)), "00:00:59");
        assert_eq!(datetime2(DateTime2::new(Date::new(739958), t)), "2026-12-09 14:36:56.1234567");
    }

    #[test]
    fn datetimeoffset_shows_local_time() {
        // 13:50:01 UTC
        let utc = Time::new((13 * 3600 + 50 * 60 + 1) * 10_000_000, 7);
        let dt = DateTime2::new(Date::new(739958), utc);
        assert_eq!(datetimeoffset(DateTimeOffset::new(dt, 7 * 60)), "2026-12-09 20:50:01.0000000 +07:00");
        assert_eq!(datetimeoffset(DateTimeOffset::new(dt, -5 * 60)), "2026-12-09 08:50:01.0000000 -05:00");
        // Lewat tengah malam: 20:00 UTC + 07:00 = 03:00 hari berikutnya
        let late = DateTime2::new(Date::new(739958), Time::new(20 * 3600 * 1000, 3));
        assert_eq!(datetimeoffset(DateTimeOffset::new(late, 420)), "2026-12-10 03:00:00.000 +07:00");
        assert_eq!(datetimeoffset(DateTimeOffset::new(DateTime2::new(Date::new(739958), Time::new(30, 0)), -330)), "2026-12-08 18:30:30 -05:30");
    }
}
