use std::panic::{catch_unwind, AssertUnwindSafe};

const STATUS_OK: i32 = 0;
const STATUS_INVALID: i32 = 1;
const STATUS_UNKNOWN_PRESET: i32 = 2;
const STATUS_PANIC: i32 = 3;

type Preset = &'static [(&'static str, &'static str)];

const BALANCED: Preset = &[
    ("CheckForUpdates", "true"),
    ("NotifyUpdates", "true"),
    ("UseFastFlagManager", "true"),
    ("LaunchWithoutVoidstrap", "false"),
    ("OptimizeRoblox", "false"),
    ("PriorityLimit", "Normal"),
    ("SelectedCpuPriority", "Automatic"),
    ("MotionBlurStrengthIndex", "0"),
    ("FrameGenModeIndex", "0"),
    ("FrameGenOverlayShow", "false"),
];
const COMPETITIVE: Preset = &[
    ("OptimizeRoblox", "true"),
    ("PriorityLimit", "Above Normal"),
    ("MotionBlurStrengthIndex", "0"),
    ("MotionBlurCustomAmount", "0"),
    ("FrameGenModeIndex", "0"),
    ("FrameGenOverlayShow", "false"),
    ("DisableSplashScreen", "true"),
    ("FpsUnlockerEnabled", "true"),
    ("DuckRobloxAudioOnUnfocus", "false"),
];
const CINEMATIC: Preset = &[
    ("OptimizeRoblox", "false"),
    ("PriorityLimit", "Normal"),
    ("MotionBlurStrengthIndex", "2"),
    ("FrameGenModeIndex", "0"),
    ("DisableSplashScreen", "false"),
    ("FpsUnlockerEnabled", "false"),
];
const LAPTOP: Preset = &[
    ("OptimizeRoblox", "false"),
    ("PriorityLimit", "Normal"),
    ("MaxConcurrentDownloads", "8"),
    ("MaxDownloadSegments", "6"),
    ("DownloadBufferKb", "1024"),
    ("MotionBlurStrengthIndex", "0"),
    ("FrameGenModeIndex", "0"),
    ("FrameGenOverlayShow", "false"),
    ("FpsUnlockerEnabled", "false"),
    ("ReduceMemoryOutOfFocus", "true"),
];
const QUIET: Preset = &[
    ("EnableAnalytics", "false"),
    ("NotificationWindowShow", "false"),
    ("EnableHeadsetLoudness", "false"),
    ("DuckRobloxAudioOnUnfocus", "true"),
];
const REPAIR: Preset = &[
    ("ForceRobloxReinstall", "true"),
    ("IsChannelEnabled", "false"),
    ("UseFastFlagManager", "true"),
    ("LaunchWithoutVoidstrap", "false"),
    ("DisableCrash", "false"),
    ("WPFSoftwareRender", "false"),
    ("ShouldExportLogs", "true"),
];

fn preset_values(id: &str) -> Option<Preset> {
    let id = id.trim();
    if id.eq_ignore_ascii_case("balanced") {
        Some(BALANCED)
    } else if id.eq_ignore_ascii_case("competitive") {
        Some(COMPETITIVE)
    } else if id.eq_ignore_ascii_case("cinematic") {
        Some(CINEMATIC)
    } else if id.eq_ignore_ascii_case("laptop") {
        Some(LAPTOP)
    } else if id.eq_ignore_ascii_case("quiet") {
        Some(QUIET)
    } else if id.eq_ignore_ascii_case("repair") {
        Some(REPAIR)
    } else {
        None
    }
}

// Built-in preset keys and values are fixed ASCII constants.
fn preset_json(id: &str) -> Option<String> {
    let pairs = preset_values(id)?;
    let mut output = String::with_capacity(pairs.len() * 40 + 2);
    output.push('{');
    for (index, (key, value)) in pairs.iter().enumerate() {
        if index != 0 {
            output.push(',');
        }
        output.push('"');
        output.push_str(key);
        output.push_str("\":\"");
        output.push_str(value);
        output.push('"');
    }
    output.push('}');
    Some(output)
}

/// Returns the ABI version expected by the managed adapter.
#[no_mangle]
pub extern "C" fn voidcontrol_version() -> u32 {
    1
}

/// Serializes one known launcher preset as a UTF-8 JSON object.
///
/// # Safety
/// id must point to id_length readable bytes. output and output_length
/// must be valid writable pointers. The returned buffer must be released with
/// voidcontrol_free using the exact returned length.
#[no_mangle]
pub unsafe extern "C" fn voidcontrol_get_preset(
    id: *const u8,
    id_length: usize,
    output: *mut *mut u8,
    output_length: *mut usize,
) -> i32 {
    if output.is_null() || output_length.is_null() {
        return STATUS_INVALID;
    }
    *output = std::ptr::null_mut();
    *output_length = 0;
    if id.is_null() {
        return STATUS_INVALID;
    }

    let result = catch_unwind(AssertUnwindSafe(|| {
        let id = std::str::from_utf8(std::slice::from_raw_parts(id, id_length))
            .map_err(|_| STATUS_INVALID)?;
        let json = preset_json(id).ok_or(STATUS_UNKNOWN_PRESET)?;
        let boxed = json.into_bytes().into_boxed_slice();
        let length = boxed.len();
        let pointer = Box::into_raw(boxed) as *mut u8;
        *output_length = length;
        *output = pointer;
        Ok::<(), i32>(())
    }));

    match result {
        Ok(Ok(())) => STATUS_OK,
        Ok(Err(status)) => status,
        Err(_) => {
            *output = std::ptr::null_mut();
            *output_length = 0;
            STATUS_PANIC
        }
    }
}

/// Releases a buffer returned by voidcontrol_get_preset.
///
/// # Safety
/// buffer and length must be the exact pointer and length returned by the
/// same library instance. A buffer may be freed only once.
#[no_mangle]
pub unsafe extern "C" fn voidcontrol_free(buffer: *mut u8, length: usize) {
    if !buffer.is_null() {
        drop(Box::from_raw(std::ptr::slice_from_raw_parts_mut(buffer, length)));
    }
}

/// A normalized snapshot of the FastFlag inputs used by the Control Center rules.
#[repr(C)]
#[derive(Clone, Copy, Default)]
pub struct FlagSnapshot {
    pub prefer_d3d11: u8,
    pub prefer_vulkan: u8,
    pub prefer_opengl: u8,
    pub debug_gray_sky: u8,
    pub texture_override_enabled: u8,
    pub texture_quality: i32,
    pub flag_count: u32,
}

// Bit assignments are mirrored by ControlAdvisor when building localized findings.
fn analyze_flags(snapshot: &FlagSnapshot) -> u32 {
    const GRAPHICS_API: u32 = 1 << 0;
    const GRAY_SKY: u32 = 1 << 1;
    const TEXTURES_LOW: u32 = 1 << 2;
    const FLAG_PILE: u32 = 1 << 3;
    const FLAG_MANY: u32 = 1 << 4;

    let forced_apis = [
        snapshot.prefer_d3d11,
        snapshot.prefer_vulkan,
        snapshot.prefer_opengl,
    ]
    .iter()
    .filter(|&&enabled| enabled != 0)
    .count();

    let mut findings = 0;
    if forced_apis > 1 {
        findings |= GRAPHICS_API;
    }
    if snapshot.debug_gray_sky != 0 {
        findings |= GRAY_SKY;
    }
    if snapshot.texture_override_enabled != 0 && (0..=1).contains(&snapshot.texture_quality) {
        findings |= TEXTURES_LOW;
    }
    if snapshot.flag_count > 250 {
        findings |= FLAG_PILE;
    } else if snapshot.flag_count > 80 {
        findings |= FLAG_MANY;
    }
    findings
}

/// Evaluates the deterministic FastFlag rules used by the Control Center.
///
/// The input is a blittable snapshot; localized text and display formatting
/// remain in the managed application.
///
/// # Safety
/// input and output must be valid pointers to readable/writable values.
#[no_mangle]
pub unsafe extern "C" fn voidcontrol_analyze_flags(
    input: *const FlagSnapshot,
    output: *mut u32,
) -> i32 {
    if output.is_null() {
        return STATUS_INVALID;
    }
    *output = 0;
    if input.is_null() {
        return STATUS_INVALID;
    }

    match catch_unwind(AssertUnwindSafe(|| analyze_flags(&*input))) {
        Ok(findings) => {
            *output = findings;
            STATUS_OK
        }
        Err(_) => {
            *output = 0;
            STATUS_PANIC
        }
    }
}

// Normalized boolean launcher settings supplied by the managed adapter.
const SET_LAUNCH_BYPASS: u16 = 1 << 0;
const SET_FASTFLAGS_ENABLED: u16 = 1 << 1;
const SET_UPDATE_CHECKS: u16 = 1 << 2;
const SET_CRASH_REPORTS_DISABLED: u16 = 1 << 3;
const SET_SOFTWARE_RENDER: u16 = 1 << 4;
const SET_COLOR_SIMULATION: u16 = 1 << 5;
const SET_ANALYTICS: u16 = 1 << 6;
const SET_LOG_EXPORT: u16 = 1 << 7;
const SET_CUSTOM_CHANNEL: u16 = 1 << 8;
const SET_FORCE_REINSTALL: u16 = 1 << 9;
const SET_NOTIFICATION_WINDOW: u16 = 1 << 10;
const SET_UPDATE_NOTICES: u16 = 1 << 11;

fn analyze_settings(enabled: u16) -> u32 {
    let mut findings = 0;
    if enabled & SET_LAUNCH_BYPASS != 0 {
        findings |= 1 << 0;
    }
    if enabled & SET_FASTFLAGS_ENABLED == 0 {
        findings |= 1 << 1;
    }
    if enabled & SET_UPDATE_CHECKS == 0 {
        findings |= 1 << 2;
    }
    if enabled & SET_CRASH_REPORTS_DISABLED != 0 {
        findings |= 1 << 3;
    }
    if enabled & SET_SOFTWARE_RENDER != 0 {
        findings |= 1 << 4;
    }
    if enabled & SET_COLOR_SIMULATION != 0 {
        findings |= 1 << 5;
    }
    if enabled & SET_ANALYTICS != 0 {
        findings |= 1 << 6;
    }
    if enabled & SET_LOG_EXPORT == 0 {
        findings |= 1 << 7;
    }
    if enabled & SET_CUSTOM_CHANNEL != 0 {
        findings |= 1 << 8;
    }
    if enabled & SET_FORCE_REINSTALL != 0 {
        findings |= 1 << 9;
    }
    if enabled & SET_NOTIFICATION_WINDOW == 0 && enabled & SET_UPDATE_NOTICES == 0 {
        findings |= 1 << 10;
    }
    findings
}

/// Evaluates the deterministic boolean launcher-setting rules.
///
/// # Safety
/// output must be a valid writable pointer to a u32.
#[no_mangle]
pub unsafe extern "C" fn voidcontrol_analyze_settings(enabled: u16, output: *mut u32) -> i32 {
    if output.is_null() {
        return STATUS_INVALID;
    }
    *output = 0;

    match catch_unwind(AssertUnwindSafe(|| analyze_settings(enabled))) {
        Ok(findings) => {
            *output = findings;
            STATUS_OK
        }
        Err(_) => {
            *output = 0;
            STATUS_PANIC
        }
    }
}

// Normalized numeric launcher settings. Parsing and defaults stay in the managed adapter
// so the Rust evaluator receives the same values the previous C# rules consumed.
#[repr(C)]
#[derive(Clone, Copy, Default)]
pub struct NumericSettingsSnapshot {
    pub processor_count: i32,
    pub cpu_limit: i32,
    pub cpu_limit_is_numeric: i32,
    pub max_concurrent_downloads: i32,
    pub max_download_segments: i32,
    pub download_buffer_kb: i32,
    pub custom_font_scale: f64,
    pub frame_generation_mode_index: i32,
    pub motion_blur_strength_index: i32,
}

fn analyze_numeric_settings(input: &NumericSettingsSnapshot) -> u32 {
    const CPU_PINNED: u32 = 1 << 0;
    const CPU_OVER: u32 = 1 << 1;
    const DOWNLOADS_SLOW: u32 = 1 << 2;
    const DOWNLOADS_HOT: u32 = 1 << 3;
    const SEGMENTS_HOT: u32 = 1 << 4;
    const BUFFER_TINY: u32 = 1 << 5;
    const FONT_SCALE: u32 = 1 << 6;
    const LATENCY_STACK: u32 = 1 << 7;

    let mut findings = 0;

    if input.cpu_limit_is_numeric != 0 {
        if input.cpu_limit <= 1 && input.processor_count >= 4 {
            findings |= CPU_PINNED;
        } else if input.cpu_limit > input.processor_count {
            findings |= CPU_OVER;
        }
    }

    if input.max_concurrent_downloads > 0 && input.max_concurrent_downloads < 4 {
        findings |= DOWNLOADS_SLOW;
    } else if input.max_concurrent_downloads > 48 {
        findings |= DOWNLOADS_HOT;
    }

    if input.max_download_segments > 32 {
        findings |= SEGMENTS_HOT;
    }

    if input.download_buffer_kb > 0 && input.download_buffer_kb < 256 {
        findings |= BUFFER_TINY;
    }

    // IEEE-754 comparisons intentionally preserve the original C# behavior:
    // NaN matches neither branch, while positive/negative infinity are out of range.
    if input.custom_font_scale < 0.75 || input.custom_font_scale > 1.8 {
        findings |= FONT_SCALE;
    }

    if input.frame_generation_mode_index > 0 && input.motion_blur_strength_index > 0 {
        findings |= LATENCY_STACK;
    }

    findings
}

/// Evaluates the deterministic numeric launcher-setting rules.
/// The managed adapter performs parsing using the legacy invariant/current-culture
/// rules and passes this fixed-layout snapshot across the C ABI.
///
/// # Safety
/// input and output must be valid pointers to readable/writable values.
#[no_mangle]
pub unsafe extern "C" fn voidcontrol_analyze_numeric_settings(
    input: *const NumericSettingsSnapshot,
    output: *mut u32,
) -> i32 {
    if output.is_null() {
        return STATUS_INVALID;
    }
    *output = 0;
    if input.is_null() {
        return STATUS_INVALID;
    }

    match catch_unwind(AssertUnwindSafe(|| analyze_numeric_settings(&*input))) {
        Ok(findings) => {
            *output = findings;
            STATUS_OK
        }
        Err(_) => {
            *output = 0;
            STATUS_PANIC
        }
    }
}


const MAX_SAFE_FIX_INPUTS: usize = 256;
const MAX_SAFE_FIX_OUTPUTS: usize = 6;
const SAFE_FIX_OUTPUT_BYTES: usize = MAX_SAFE_FIX_OUTPUTS * 2;

#[derive(Clone, Copy, PartialEq, Eq)]
struct SafeFixEntry {
    setting_id: u8,
    value_id: u8,
}

fn safe_fix_for_finding(finding_id: u8) -> Option<SafeFixEntry> {
    let entry = match finding_id {
        1 => SafeFixEntry { setting_id: 1, value_id: 1 }, // bypass-launcher -> false
        2 | 3 => SafeFixEntry { setting_id: 2, value_id: 2 }, // priority -> Above Normal
        4 | 5 => SafeFixEntry { setting_id: 3, value_id: 3 }, // CPU affinity -> Automatic
        6 => SafeFixEntry { setting_id: 4, value_id: 4 }, // downloads -> 20
        7 => SafeFixEntry { setting_id: 5, value_id: 5 }, // segments -> 12
        8 => SafeFixEntry { setting_id: 6, value_id: 6 }, // buffer -> 2048
        _ => return None,
    };
    Some(entry)
}

/// Evaluates the allowlisted, non-destructive Safe Fix mapping.
/// The input order is significant and is preserved in the output.
fn analyze_safe_fixes(finding_ids: &[u8], output: &mut [u8]) -> usize {
    // Make the pure evaluator deterministic even when called directly by tests.
    // The FFI layer separately clears its caller-owned buffer before validation.
    output.fill(0);

    let mut seen_settings: u8 = 0;
    let mut count = 0;

    for &finding_id in finding_ids {
        let Some(entry) = safe_fix_for_finding(finding_id) else {
            continue;
        };
        let setting_bit = 1u8 << (entry.setting_id - 1);
        if seen_settings & setting_bit != 0 {
            continue;
        }
        seen_settings |= setting_bit;

        let offset = count * 2;
        output[offset] = entry.setting_id;
        output[offset + 1] = entry.value_id;
        count += 1;
    }

    count
}

/// Returns ordered Safe Fix entries as (setting_id, value_id) byte pairs.
/// The caller owns the output buffer; no native memory is allocated.
///
/// # Safety
/// For a non-zero input length, finding_ids must point to that many readable
/// bytes. output must point to at least 12 writable bytes. output_count must
/// point to a writable usize.
#[no_mangle]
pub unsafe extern "C" fn voidcontrol_analyze_safe_fixes(
    finding_ids: *const u8,
    finding_count: usize,
    output: *mut u8,
    output_capacity: usize,
    output_count: *mut usize,
) -> i32 {
    if output_count.is_null() {
        return STATUS_INVALID;
    }
    *output_count = 0;

    if output.is_null() || output_capacity < SAFE_FIX_OUTPUT_BYTES {
        return STATUS_INVALID;
    }
    let output_slice = std::slice::from_raw_parts_mut(output, SAFE_FIX_OUTPUT_BYTES);
    output_slice.fill(0);

    if finding_count > MAX_SAFE_FIX_INPUTS {
        return STATUS_INVALID;
    }
    if finding_count > 0 && finding_ids.is_null() {
        return STATUS_INVALID;
    }

    let result = catch_unwind(AssertUnwindSafe(|| {
        let input = if finding_count == 0 {
            &[][..]
        } else {
            std::slice::from_raw_parts(finding_ids, finding_count)
        };
        analyze_safe_fixes(input, output_slice)
    }));

    match result {
        Ok(count) => {
            *output_count = count;
            STATUS_OK
        }
        Err(_) => {
            std::slice::from_raw_parts_mut(output, SAFE_FIX_OUTPUT_BYTES).fill(0);
            *output_count = 0;
            STATUS_PANIC
        }
    }
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn recognizes_preset_ids_without_case_or_outer_whitespace_sensitivity() {
        for id in ["balanced", "BALANCED", " Balanced ", "competitive", "CINEMATIC", "laptop", "Quiet", "repair"] {
            assert!(preset_values(id).is_some());
        }
        assert!(preset_values("unknown").is_none());
        assert!(preset_values("").is_none());
    }

    #[test]
    fn balanced_preset_matches_the_existing_settings_catalog() {
        assert_eq!(
            preset_json("balanced").as_deref(),
            Some(r#"{"CheckForUpdates":"true","NotifyUpdates":"true","UseFastFlagManager":"true","LaunchWithoutVoidstrap":"false","OptimizeRoblox":"false","PriorityLimit":"Normal","SelectedCpuPriority":"Automatic","MotionBlurStrengthIndex":"0","FrameGenModeIndex":"0","FrameGenOverlayShow":"false"}"#)
        );
    }

    #[test]
    fn competitive_preset_matches_the_existing_settings_catalog() {
        assert_eq!(
            preset_json("competitive").as_deref(),
            Some(r#"{"OptimizeRoblox":"true","PriorityLimit":"Above Normal","MotionBlurStrengthIndex":"0","MotionBlurCustomAmount":"0","FrameGenModeIndex":"0","FrameGenOverlayShow":"false","DisableSplashScreen":"true","FpsUnlockerEnabled":"true","DuckRobloxAudioOnUnfocus":"false"}"#)
        );
    }

    #[test]
    fn cinematic_preset_matches_the_existing_settings_catalog() {
        assert_eq!(
            preset_json("cinematic").as_deref(),
            Some(r#"{"OptimizeRoblox":"false","PriorityLimit":"Normal","MotionBlurStrengthIndex":"2","FrameGenModeIndex":"0","DisableSplashScreen":"false","FpsUnlockerEnabled":"false"}"#)
        );
    }

    #[test]
    fn laptop_preset_matches_the_existing_settings_catalog() {
        assert_eq!(
            preset_json("laptop").as_deref(),
            Some(r#"{"OptimizeRoblox":"false","PriorityLimit":"Normal","MaxConcurrentDownloads":"8","MaxDownloadSegments":"6","DownloadBufferKb":"1024","MotionBlurStrengthIndex":"0","FrameGenModeIndex":"0","FrameGenOverlayShow":"false","FpsUnlockerEnabled":"false","ReduceMemoryOutOfFocus":"true"}"#)
        );
    }

    #[test]
    fn quiet_preset_matches_the_existing_settings_catalog() {
        assert_eq!(
            preset_json("quiet").as_deref(),
            Some(r#"{"EnableAnalytics":"false","NotificationWindowShow":"false","EnableHeadsetLoudness":"false","DuckRobloxAudioOnUnfocus":"true"}"#)
        );
    }

    #[test]
    fn repair_preset_matches_the_existing_settings_catalog() {
        assert_eq!(
            preset_json("repair").as_deref(),
            Some(r#"{"ForceRobloxReinstall":"true","IsChannelEnabled":"false","UseFastFlagManager":"true","LaunchWithoutVoidstrap":"false","DisableCrash":"false","WPFSoftwareRender":"false","ShouldExportLogs":"true"}"#)
        );
    }

    #[test]
    fn unknown_preset_does_not_allocate_a_buffer() {
        let id = b"not-a-preset";
        let mut output = std::ptr::null_mut();
        let mut length = 99usize;
        let status = unsafe { voidcontrol_get_preset(id.as_ptr(), id.len(), &mut output, &mut length) };
        assert_eq!(status, STATUS_UNKNOWN_PRESET);
        assert!(output.is_null());
        assert_eq!(length, 0);
    }

    #[test]
    fn null_identifier_resets_outputs_before_returning_invalid() {
        let mut output = 1usize as *mut u8;
        let mut length = 99usize;
        let status = unsafe {
            voidcontrol_get_preset(std::ptr::null(), 0, &mut output, &mut length)
        };
        assert_eq!(status, STATUS_INVALID);
        assert!(output.is_null());
        assert_eq!(length, 0);
    }

    #[test]
    fn c_abi_allocates_and_releases_the_exact_buffer() {
        let id = b"quiet";
        let mut output = std::ptr::null_mut();
        let mut length = 0usize;
        let status = unsafe { voidcontrol_get_preset(id.as_ptr(), id.len(), &mut output, &mut length) };
        assert_eq!(status, STATUS_OK);
        assert!(!output.is_null());
        let json = unsafe { std::slice::from_raw_parts(output, length) };
        assert_eq!(std::str::from_utf8(json).unwrap(), preset_json("quiet").unwrap());
        unsafe { voidcontrol_free(output, length) };
    }

    fn default_snapshot() -> FlagSnapshot {
        FlagSnapshot {
            prefer_d3d11: 0,
            prefer_vulkan: 0,
            prefer_opengl: 0,
            debug_gray_sky: 0,
            texture_override_enabled: 0,
            texture_quality: -1,
            flag_count: 0,
        }
    }

    #[test]
    fn flag_analysis_requires_multiple_forced_graphics_apis() {
        let mut input = default_snapshot();
        input.prefer_d3d11 = 1;
        assert_eq!(analyze_flags(&input), 0);
        input.prefer_vulkan = 1;
        assert_eq!(analyze_flags(&input), 1 << 0);
        input.prefer_opengl = 1;
        assert_eq!(analyze_flags(&input), 1 << 0);
    }

    #[test]
    fn flag_analysis_reports_debug_sky_and_only_very_low_texture_levels() {
        let mut input = default_snapshot();
        input.debug_gray_sky = 1;
        assert_eq!(analyze_flags(&input), 1 << 1);

        input.debug_gray_sky = 0;
        input.texture_override_enabled = 1;
        for level in [0, 1] {
            input.texture_quality = level;
            assert_eq!(analyze_flags(&input), 1 << 2);
        }
        for level in [-1, 2, 3, 100] {
            input.texture_quality = level;
            assert_eq!(analyze_flags(&input), 0);
        }
        input.texture_override_enabled = 0;
        input.texture_quality = 0;
        assert_eq!(analyze_flags(&input), 0);
    }

    #[test]
    fn flag_analysis_preserves_count_threshold_boundaries() {
        let mut input = default_snapshot();
        for count in [0, 80, 81, 250] {
            input.flag_count = count;
            assert_eq!(analyze_flags(&input), if count > 80 { 1 << 4 } else { 0 });
        }
        for count in [251, 252, u32::MAX] {
            input.flag_count = count;
            assert_eq!(analyze_flags(&input), 1 << 3);
        }
    }

    #[test]
    fn flag_analysis_c_abi_rejects_null_pointers_and_initializes_output() {
        let input = default_snapshot();
        let mut output = u32::MAX;
        let status = unsafe { voidcontrol_analyze_flags(&input, &mut output) };
        assert_eq!(status, STATUS_OK);
        assert_eq!(output, 0);

        output = u32::MAX;
        let status = unsafe { voidcontrol_analyze_flags(std::ptr::null(), &mut output) };
        assert_eq!(status, STATUS_INVALID);
        assert_eq!(output, 0);

        let status = unsafe { voidcontrol_analyze_flags(&input, std::ptr::null_mut()) };
        assert_eq!(status, STATUS_INVALID);
    }

    #[test]
    fn flag_snapshot_has_a_stable_c_layout() {
        assert_eq!(std::mem::size_of::<FlagSnapshot>(), 16);
        assert_eq!(std::mem::align_of::<FlagSnapshot>(), 4);
    }
    const DEFAULT_SETTINGS: u16 =
        SET_FASTFLAGS_ENABLED
        | SET_UPDATE_CHECKS
        | SET_ANALYTICS
        | SET_LOG_EXPORT
        | SET_NOTIFICATION_WINDOW
        | SET_UPDATE_NOTICES;

    #[test]
    fn settings_analysis_maps_each_boolean_rule() {
        assert_eq!(
            analyze_settings(DEFAULT_SETTINGS | SET_LAUNCH_BYPASS),
            (1 << 0) | (1 << 6)
        );
        assert_eq!(
            analyze_settings(DEFAULT_SETTINGS & !SET_FASTFLAGS_ENABLED),
            (1 << 1) | (1 << 6)
        );
        assert_eq!(
            analyze_settings(DEFAULT_SETTINGS & !SET_UPDATE_CHECKS),
            (1 << 2) | (1 << 6)
        );
        assert_eq!(
            analyze_settings(DEFAULT_SETTINGS | SET_CRASH_REPORTS_DISABLED),
            (1 << 3) | (1 << 6)
        );
        assert_eq!(
            analyze_settings(DEFAULT_SETTINGS | SET_SOFTWARE_RENDER),
            (1 << 4) | (1 << 6)
        );
        assert_eq!(
            analyze_settings(DEFAULT_SETTINGS | SET_COLOR_SIMULATION),
            (1 << 5) | (1 << 6)
        );
        assert_eq!(analyze_settings(DEFAULT_SETTINGS), 1 << 6);
        assert_eq!(
            analyze_settings(DEFAULT_SETTINGS & !SET_LOG_EXPORT),
            (1 << 6) | (1 << 7)
        );
        assert_eq!(
            analyze_settings(DEFAULT_SETTINGS | SET_CUSTOM_CHANNEL),
            (1 << 6) | (1 << 8)
        );
        assert_eq!(
            analyze_settings(DEFAULT_SETTINGS | SET_FORCE_REINSTALL),
            (1 << 6) | (1 << 9)
        );
    }

    #[test]
    fn settings_analysis_notification_rule_requires_both_channels_off() {
        assert_eq!(analyze_settings(DEFAULT_SETTINGS), 1 << 6);
        assert_eq!(
            analyze_settings(DEFAULT_SETTINGS & !SET_NOTIFICATION_WINDOW),
            1 << 6
        );
        assert_eq!(
            analyze_settings(DEFAULT_SETTINGS & !SET_UPDATE_NOTICES),
            1 << 6
        );
        assert_eq!(
            analyze_settings(DEFAULT_SETTINGS & !SET_NOTIFICATION_WINDOW & !SET_UPDATE_NOTICES),
            (1 << 6) | (1 << 10)
        );
    }

    #[test]
    fn settings_analysis_c_abi_initializes_output_and_rejects_null() {
        let mut output = u32::MAX;
        assert_eq!(
            unsafe { voidcontrol_analyze_settings(DEFAULT_SETTINGS, &mut output) },
            STATUS_OK
        );
        assert_eq!(output, 1 << 6);
        assert_eq!(
            unsafe { voidcontrol_analyze_settings(DEFAULT_SETTINGS, std::ptr::null_mut()) },
            STATUS_INVALID
        );
    }


    fn default_numeric_snapshot() -> NumericSettingsSnapshot {
        NumericSettingsSnapshot {
            processor_count: 8,
            cpu_limit: 0,
            cpu_limit_is_numeric: 0,
            max_concurrent_downloads: 20,
            max_download_segments: 12,
            download_buffer_kb: 2048,
            custom_font_scale: 1.0,
            frame_generation_mode_index: 0,
            motion_blur_strength_index: 0,
        }
    }

    #[test]
    fn numeric_cpu_rules_preserve_affinity_thresholds() {
        let mut input = default_numeric_snapshot();
        input.cpu_limit_is_numeric = 1;

        input.cpu_limit = 1;
        input.processor_count = 4;
        assert_eq!(analyze_numeric_settings(&input), 1 << 0);

        input.processor_count = 3;
        assert_eq!(analyze_numeric_settings(&input), 0);

        input.cpu_limit = 4;
        input.processor_count = 3;
        assert_eq!(analyze_numeric_settings(&input), 1 << 1);

        input.cpu_limit = 3;
        assert_eq!(analyze_numeric_settings(&input), 0);

        input.cpu_limit_is_numeric = 0;
        input.cpu_limit = 64;
        assert_eq!(analyze_numeric_settings(&input), 0);
    }

    #[test]
    fn numeric_download_rules_preserve_zero_and_threshold_boundaries() {
        let mut input = default_numeric_snapshot();
        for count in [-1, 0, 4, 20, 48] {
            input.max_concurrent_downloads = count;
            assert_eq!(analyze_numeric_settings(&input), 0);
        }

        for count in [1, 2, 3] {
            input.max_concurrent_downloads = count;
            assert_eq!(analyze_numeric_settings(&input), 1 << 2);
        }

        for count in [49, 64, i32::MAX] {
            input.max_concurrent_downloads = count;
            assert_eq!(analyze_numeric_settings(&input), 1 << 3);
        }
    }

    #[test]
    fn numeric_segment_and_buffer_rules_preserve_boundaries() {
        let mut input = default_numeric_snapshot();
        for count in [-1, 0, 12, 32] {
            input.max_download_segments = count;
            assert_eq!(analyze_numeric_settings(&input), 0);
        }
        input.max_download_segments = 33;
        assert_eq!(analyze_numeric_settings(&input), 1 << 4);

        input = default_numeric_snapshot();
        for size in [-1, 0, 256, 2048] {
            input.download_buffer_kb = size;
            assert_eq!(analyze_numeric_settings(&input), 0);
        }
        for size in [1, 128, 255] {
            input.download_buffer_kb = size;
            assert_eq!(analyze_numeric_settings(&input), 1 << 5);
        }
    }

    #[test]
    fn numeric_font_scale_preserves_inclusive_range_and_ieee_values() {
        let mut input = default_numeric_snapshot();
        for scale in [0.75, 1.0, 1.8, f64::NAN] {
            input.custom_font_scale = scale;
            assert_eq!(analyze_numeric_settings(&input), 0);
        }
        for scale in [0.0, 0.749, 1.801, f64::INFINITY, f64::NEG_INFINITY] {
            input.custom_font_scale = scale;
            assert_eq!(analyze_numeric_settings(&input), 1 << 6);
        }
    }

    #[test]
    fn numeric_frame_generation_and_blur_rule_requires_both_enabled() {
        let mut input = default_numeric_snapshot();
        input.frame_generation_mode_index = 1;
        assert_eq!(analyze_numeric_settings(&input), 0);

        input.motion_blur_strength_index = 1;
        assert_eq!(analyze_numeric_settings(&input), 1 << 7);

        input.frame_generation_mode_index = 0;
        assert_eq!(analyze_numeric_settings(&input), 0);

        input.frame_generation_mode_index = -1;
        input.motion_blur_strength_index = 2;
        assert_eq!(analyze_numeric_settings(&input), 0);
    }

    #[test]
    fn numeric_snapshot_has_the_expected_c_layout() {
        assert_eq!(std::mem::size_of::<NumericSettingsSnapshot>(), 40);
        assert_eq!(std::mem::align_of::<NumericSettingsSnapshot>(), 8);
        assert_eq!(std::mem::offset_of!(NumericSettingsSnapshot, processor_count), 0);
        assert_eq!(std::mem::offset_of!(NumericSettingsSnapshot, cpu_limit), 4);
        assert_eq!(std::mem::offset_of!(NumericSettingsSnapshot, cpu_limit_is_numeric), 8);
        assert_eq!(std::mem::offset_of!(NumericSettingsSnapshot, max_concurrent_downloads), 12);
        assert_eq!(std::mem::offset_of!(NumericSettingsSnapshot, max_download_segments), 16);
        assert_eq!(std::mem::offset_of!(NumericSettingsSnapshot, download_buffer_kb), 20);
        assert_eq!(std::mem::offset_of!(NumericSettingsSnapshot, custom_font_scale), 24);
        assert_eq!(std::mem::offset_of!(NumericSettingsSnapshot, frame_generation_mode_index), 32);
        assert_eq!(std::mem::offset_of!(NumericSettingsSnapshot, motion_blur_strength_index), 36);
    }

    #[test]
    fn numeric_settings_abi_initializes_output_and_rejects_null() {
        let input = default_numeric_snapshot();
        let mut output = u32::MAX;
        assert_eq!(
            unsafe { voidcontrol_analyze_numeric_settings(&input, &mut output) },
            STATUS_OK
        );
        assert_eq!(output, 0);

        output = u32::MAX;
        assert_eq!(
            unsafe { voidcontrol_analyze_numeric_settings(std::ptr::null(), &mut output) },
            STATUS_INVALID
        );
        assert_eq!(output, 0);

        assert_eq!(
            unsafe { voidcontrol_analyze_numeric_settings(&input, std::ptr::null_mut()) },
            STATUS_INVALID
        );
    }



    #[test]
    fn safe_fixes_map_all_allowlisted_findings() {
        let finding_ids = [1, 2, 4, 6, 7, 8];
        let mut output = [0u8; SAFE_FIX_OUTPUT_BYTES];
        let count = analyze_safe_fixes(&finding_ids, &mut output);
        assert_eq!(count, 6);
        assert_eq!(
            &output,
            &[1, 1, 2, 2, 3, 3, 4, 4, 5, 5, 6, 6]
        );
    }

    #[test]
    fn safe_fixes_preserve_report_order_and_deduplicate_settings() {
        let finding_ids = [3, 1, 7, 5, 6, 8, 2, 4, 99];
        let mut output = [0u8; SAFE_FIX_OUTPUT_BYTES];
        let count = analyze_safe_fixes(&finding_ids, &mut output);
        assert_eq!(count, 6);
        assert_eq!(
            &output,
            &[2, 2, 1, 1, 5, 5, 3, 3, 4, 4, 6, 6]
        );
    }

    #[test]
    fn safe_fixes_ignore_unknown_ids_and_empty_input() {
        let mut output = [0xFFu8; SAFE_FIX_OUTPUT_BYTES];
        assert_eq!(analyze_safe_fixes(&[0, 9, 255], &mut output), 0);
        assert_eq!(output, [0; SAFE_FIX_OUTPUT_BYTES]);

        assert_eq!(analyze_safe_fixes(&[], &mut output), 0);
        assert_eq!(output, [0; SAFE_FIX_OUTPUT_BYTES]);
    }

    #[test]
    fn safe_fixes_abi_accepts_empty_input_and_rejects_invalid_buffers() {
        let mut output = [0xFFu8; SAFE_FIX_OUTPUT_BYTES];
        let mut count = usize::MAX;
        assert_eq!(
            unsafe {
                voidcontrol_analyze_safe_fixes(
                    std::ptr::null(),
                    0,
                    output.as_mut_ptr(),
                    output.len(),
                    &mut count
                )
            },
            STATUS_OK
        );
        assert_eq!(count, 0);
        assert_eq!(output, [0; SAFE_FIX_OUTPUT_BYTES]);

        count = usize::MAX;
        assert_eq!(
            unsafe {
                voidcontrol_analyze_safe_fixes(
                    std::ptr::null(),
                    1,
                    output.as_mut_ptr(),
                    output.len(),
                    &mut count
                )
            },
            STATUS_INVALID
        );
        assert_eq!(count, 0);

        count = usize::MAX;
        assert_eq!(
            unsafe {
                voidcontrol_analyze_safe_fixes(
                    std::ptr::null(),
                    0,
                    output.as_mut_ptr(),
                    SAFE_FIX_OUTPUT_BYTES - 1,
                    &mut count
                )
            },
            STATUS_INVALID
        );
        assert_eq!(count, 0);
        assert_eq!(output, [0; SAFE_FIX_OUTPUT_BYTES]);

        let input = [1u8];
        assert_eq!(
            unsafe {
                voidcontrol_analyze_safe_fixes(
                    input.as_ptr(),
                    input.len(),
                    output.as_mut_ptr(),
                    output.len(),
                    std::ptr::null_mut()
                )
            },
            STATUS_INVALID
        );

        count = usize::MAX;
        assert_eq!(
            unsafe {
                voidcontrol_analyze_safe_fixes(
                    input.as_ptr(),
                    MAX_SAFE_FIX_INPUTS + 1,
                    output.as_mut_ptr(),
                    output.len(),
                    &mut count
                )
            },
            STATUS_INVALID
        );
        assert_eq!(count, 0);
    }


}
