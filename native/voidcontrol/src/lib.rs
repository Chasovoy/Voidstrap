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
}
