#![cfg(windows)]

use core::ffi::c_void;
use std::mem::size_of;
use std::panic::{catch_unwind, AssertUnwindSafe};

type Handle = *mut c_void;

const PROCESS_MEMORY_PRIORITY: i32 = 0;
const ERROR_INVALID_HANDLE: u32 = 6;
const ERROR_INVALID_PARAMETER: u32 = 87;
const ERROR_GEN_FAILURE: u32 = 31;
const ERROR_UNHANDLED_EXCEPTION: u32 = 574;

#[repr(C)]
struct ProcessMemoryPriorityInformation {
    memory_priority: u32,
}

#[link(name = "kernel32")]
unsafe extern "system" {
    fn SetProcessInformation(
        process: Handle,
        process_information_class: i32,
        process_information: *mut c_void,
        process_information_size: u32,
    ) -> i32;
    fn GetLastError() -> u32;
    fn SetLastError(error: u32);
    fn SetPriorityClass(process: Handle, priority_class: u32) -> i32;
    fn GetProcessAffinityMask(
        process: Handle,
        process_affinity_mask: *mut usize,
        system_affinity_mask: *mut usize,
    ) -> i32;
    fn SetProcessAffinityMask(process: Handle, process_affinity_mask: usize) -> i32;
}

#[link(name = "psapi")]
unsafe extern "system" {
    fn EmptyWorkingSet(process: Handle) -> i32;
}

fn guarded_status(operation: impl FnOnce() -> u32) -> u32 {
    catch_unwind(AssertUnwindSafe(operation)).unwrap_or(ERROR_UNHANDLED_EXCEPTION)
}

/// Returns the ABI version for the Windows process-memory library.
#[no_mangle]
pub extern "C" fn voidprocess_version() -> u32 {
    1
}

/// Sets the target process memory priority.
///
/// Memory priority values are the Windows PROCESS_MEMORY_PRIORITY_INFORMATION
/// range (1 through 5). The process HANDLE is borrowed and is never closed here.
///
/// # Safety
/// The caller must pass a valid process HANDLE owned by the caller.
#[no_mangle]
pub extern "C" fn voidprocess_set_memory_priority(
    process_handle: usize,
    memory_priority: u32,
) -> u32 {
    if process_handle == 0 {
        return ERROR_INVALID_HANDLE;
    }
    if !(1..=5).contains(&memory_priority) {
        return ERROR_INVALID_PARAMETER;
    }

    guarded_status(|| {
        let mut information = ProcessMemoryPriorityInformation { memory_priority };
        let success = unsafe {
            SetProcessInformation(
                process_handle as Handle,
                PROCESS_MEMORY_PRIORITY,
                &mut information as *mut ProcessMemoryPriorityInformation as *mut c_void,
                size_of::<ProcessMemoryPriorityInformation>() as u32,
            )
        };
        if success != 0 {
            0
        } else {
            let error = unsafe { GetLastError() };
            if error == 0 { ERROR_GEN_FAILURE } else { error }
        }
    })
}

/// Trims a process working set using Psapi's EmptyWorkingSet API.
///
/// The process HANDLE is borrowed and is never closed here.
///
/// # Safety
/// The caller must pass a valid process HANDLE owned by the caller.
#[no_mangle]
pub extern "C" fn voidprocess_trim_working_set(process_handle: usize) -> u32 {
    if process_handle == 0 {
        return ERROR_INVALID_HANDLE;
    }

    guarded_status(|| {
        let success = unsafe { EmptyWorkingSet(process_handle as Handle) };
        if success != 0 {
            0
        } else {
            let error = unsafe { GetLastError() };
            if error == 0 { ERROR_GEN_FAILURE } else { error }
        }
    })
}


const PRIORITY_IDLE: u32 = 0x0000_0040;
const PRIORITY_BELOW_NORMAL: u32 = 0x0000_4000;
const PRIORITY_NORMAL: u32 = 0x0000_0020;
const PRIORITY_ABOVE_NORMAL: u32 = 0x0000_8000;
const PRIORITY_HIGH: u32 = 0x0000_0080;
const PRIORITY_REALTIME: u32 = 0x0000_0100;

fn is_supported_priority_class(priority_class: u32) -> bool {
    matches!(
        priority_class,
        PRIORITY_IDLE
            | PRIORITY_BELOW_NORMAL
            | PRIORITY_NORMAL
            | PRIORITY_ABOVE_NORMAL
            | PRIORITY_HIGH
            | PRIORITY_REALTIME
    )
}

/// Sets a Windows process scheduling priority class.
///
/// The allowed values match the Win32 priority-class constants used by
/// System.Diagnostics.ProcessPriorityClass. The process HANDLE is borrowed.
///
/// # Safety
/// The caller must pass a valid process HANDLE owned by the caller.
#[no_mangle]
pub extern "C" fn voidprocess_set_priority_class(
    process_handle: usize,
    priority_class: u32,
) -> u32 {
    if process_handle == 0 {
        return ERROR_INVALID_HANDLE;
    }
    if !is_supported_priority_class(priority_class) {
        return ERROR_INVALID_PARAMETER;
    }

    guarded_status(|| unsafe {
        SetLastError(0);
        if SetPriorityClass(process_handle as Handle, priority_class) != 0 {
            0
        } else {
            let error = GetLastError();
            if error == 0 { ERROR_GEN_FAILURE } else { error }
        }
    })
}

/// Reads the process and system affinity masks for a Windows process.
///
/// Both output masks are pointer-sized and the ABI is built for Windows x64.
/// The process HANDLE is borrowed.
///
/// # Safety
/// The handle and both output pointers must be valid.
#[no_mangle]
pub extern "C" fn voidprocess_get_affinity_mask(
    process_handle: usize,
    process_affinity_mask: *mut usize,
    system_affinity_mask: *mut usize,
) -> u32 {
    if process_affinity_mask.is_null() || system_affinity_mask.is_null() {
        return ERROR_INVALID_PARAMETER;
    }
    unsafe {
        *process_affinity_mask = 0;
        *system_affinity_mask = 0;
    }
    if process_handle == 0 {
        return ERROR_INVALID_HANDLE;
    }

    guarded_status(|| unsafe {
        SetLastError(0);
        if GetProcessAffinityMask(
            process_handle as Handle,
            process_affinity_mask,
            system_affinity_mask,
        ) != 0
        {
            0
        } else {
            let error = GetLastError();
            if error == 0 { ERROR_GEN_FAILURE } else { error }
        }
    })
}

/// Sets a Windows process affinity mask.
///
/// A zero mask is rejected before calling Windows. The OS validates that all
/// requested processors belong to the process's allowed system mask.
///
/// # Safety
/// The caller must pass a valid process HANDLE owned by the caller.
#[no_mangle]
pub extern "C" fn voidprocess_set_affinity_mask(
    process_handle: usize,
    process_affinity_mask: usize,
) -> u32 {
    if process_handle == 0 {
        return ERROR_INVALID_HANDLE;
    }
    if process_affinity_mask == 0 {
        return ERROR_INVALID_PARAMETER;
    }

    guarded_status(|| unsafe {
        SetLastError(0);
        if SetProcessAffinityMask(process_handle as Handle, process_affinity_mask) != 0 {
            0
        } else {
            let error = GetLastError();
            if error == 0 { ERROR_GEN_FAILURE } else { error }
        }
    })
}



const PROCESS_SET_QUOTA: u32 = 0x0100;
const PROCESS_QUERY_LIMITED_INFORMATION: u32 = 0x1000;
const QUOTA_LIMITS_HARDWS_MIN_DISABLE: u32 = 0x2;
const QUOTA_LIMITS_HARDWS_MAX_ENABLE: u32 = 0x4;
const QUOTA_LIMITS_HARDWS_MAX_DISABLE: u32 = 0x8;
const WORKING_SET_MODE_REMOVE_LIMIT: u32 = 0;
const WORKING_SET_MODE_APPLY_LIMIT: u32 = 1;
const WORKING_SET_STAGE_OPEN_PROCESS: u32 = 1;
const WORKING_SET_STAGE_QUERY: u32 = 2;
const WORKING_SET_STAGE_SET: u32 = 3;
const WORKING_SET_DISPOSITION_UNCHANGED: u32 = 0;
const WORKING_SET_DISPOSITION_REMOVED: u32 = 1;
const WORKING_SET_DISPOSITION_APPLIED: u32 = 2;

#[link(name = "kernel32")]
unsafe extern "system" {
    fn OpenProcess(desired_access: u32, inherit_handle: i32, process_id: u32) -> Handle;
    fn CloseHandle(handle: Handle) -> i32;
    fn GetProcessWorkingSetSizeEx(
        process: Handle,
        minimum_working_set_size: *mut usize,
        maximum_working_set_size: *mut usize,
        flags: *mut u32,
    ) -> i32;
    fn SetProcessWorkingSetSizeEx(
        process: Handle,
        minimum_working_set_size: usize,
        maximum_working_set_size: usize,
        flags: u32,
    ) -> i32;
}

struct OwnedProcessHandle(Handle);

impl Drop for OwnedProcessHandle {
    fn drop(&mut self) {
        if !self.0.is_null() {
            unsafe { CloseHandle(self.0); }
        }
    }
}

fn last_win32_error() -> u32 {
    let error = unsafe { GetLastError() };
    if error == 0 { ERROR_GEN_FAILURE } else { error }
}

fn calculate_working_set_floor(current_minimum: usize, minimum_floor_bytes: u64, limit_bytes: u64) -> usize {
    let required_minimum = minimum_floor_bytes.min(usize::MAX as u64) as usize;
    let maximum_allowed = (limit_bytes / 4).min(usize::MAX as u64) as usize;
    current_minimum.max(required_minimum).min(maximum_allowed)
}

/// Applies or removes the hard working-set limit for a process ID.
/// The process handle is owned and closed in Rust; no HANDLE crosses the FFI boundary.
/// Stage identifies the failing Win32 operation. Disposition is set for successful calls.
///
/// # Safety
/// Both output pointers must be writable and must not alias each other.
#[no_mangle]
pub extern "C" fn voidprocess_configure_working_set(
    process_id: u32,
    mode: u32,
    limit_bytes: u64,
    minimum_floor_bytes: u64,
    stage: *mut u32,
    disposition: *mut u32,
) -> u32 {
    if stage.is_null() || disposition.is_null() {
        return ERROR_INVALID_PARAMETER;
    }
    unsafe {
        *stage = 0;
        *disposition = WORKING_SET_DISPOSITION_UNCHANGED;
    }

    if process_id == 0
        || !matches!(mode, WORKING_SET_MODE_REMOVE_LIMIT | WORKING_SET_MODE_APPLY_LIMIT)
        || (mode == WORKING_SET_MODE_APPLY_LIMIT
            && (limit_bytes == 0 || minimum_floor_bytes == 0 || limit_bytes > usize::MAX as u64))
    {
        return ERROR_INVALID_PARAMETER;
    }

    guarded_status(|| unsafe {
        SetLastError(0);
        let raw_handle = OpenProcess(PROCESS_SET_QUOTA | PROCESS_QUERY_LIMITED_INFORMATION, 0, process_id);
        if raw_handle.is_null() {
            *stage = WORKING_SET_STAGE_OPEN_PROCESS;
            return last_win32_error();
        }

        let process = OwnedProcessHandle(raw_handle);
        let mut minimum = 0usize;
        let mut maximum = 0usize;
        let mut flags = 0u32;

        SetLastError(0);
        if GetProcessWorkingSetSizeEx(process.0, &mut minimum, &mut maximum, &mut flags) == 0 {
            *stage = WORKING_SET_STAGE_QUERY;
            return last_win32_error();
        }

        if mode == WORKING_SET_MODE_REMOVE_LIMIT {
            if (flags & QUOTA_LIMITS_HARDWS_MAX_ENABLE) == 0 {
                return 0;
            }

            *stage = WORKING_SET_STAGE_SET;
            SetLastError(0);
            if SetProcessWorkingSetSizeEx(
                process.0,
                minimum,
                maximum,
                QUOTA_LIMITS_HARDWS_MIN_DISABLE | QUOTA_LIMITS_HARDWS_MAX_DISABLE,
            ) == 0 {
                return last_win32_error();
            }
            *disposition = WORKING_SET_DISPOSITION_REMOVED;
            return 0;
        }

        let requested_maximum = limit_bytes as usize;
        if (flags & QUOTA_LIMITS_HARDWS_MAX_ENABLE) != 0 && maximum == requested_maximum {
            return 0;
        }

        let requested_minimum = calculate_working_set_floor(minimum, minimum_floor_bytes, limit_bytes);
        *stage = WORKING_SET_STAGE_SET;
        SetLastError(0);
        if SetProcessWorkingSetSizeEx(
            process.0,
            requested_minimum,
            requested_maximum,
            QUOTA_LIMITS_HARDWS_MIN_DISABLE | QUOTA_LIMITS_HARDWS_MAX_ENABLE,
        ) == 0 {
            return last_win32_error();
        }

        *disposition = WORKING_SET_DISPOSITION_APPLIED;
        0
    })
}

#[cfg(test)]
mod tests {
    use super::*;




    #[test]
    fn calculates_working_set_floor_without_exceeding_one_quarter_of_limit() {
        const SIXTY_FOUR_MB: u64 = 64 * 1024 * 1024;
        const FOUR_GB: u64 = 4 * 1024 * 1024 * 1024;
        assert_eq!(calculate_working_set_floor(32 * 1024 * 1024, SIXTY_FOUR_MB, FOUR_GB), 64 * 1024 * 1024);
        assert_eq!(calculate_working_set_floor(128 * 1024 * 1024, SIXTY_FOUR_MB, FOUR_GB), 128 * 1024 * 1024);
        assert_eq!(calculate_working_set_floor(2 * 1024 * 1024 * 1024, SIXTY_FOUR_MB, FOUR_GB), FOUR_GB as usize / 4);
    }

    #[test]
    fn rejects_invalid_working_set_requests_before_opening_a_process() {
        let mut stage = u32::MAX;
        let mut disposition = u32::MAX;
        assert_eq!(
            voidprocess_configure_working_set(0, WORKING_SET_MODE_APPLY_LIMIT, 1024, 64, &mut stage, &mut disposition),
            ERROR_INVALID_PARAMETER
        );
        assert_eq!(stage, 0);
        assert_eq!(disposition, WORKING_SET_DISPOSITION_UNCHANGED);
        assert_eq!(
            voidprocess_configure_working_set(1, 99, 1024, 64, &mut stage, &mut disposition),
            ERROR_INVALID_PARAMETER
        );
        assert_eq!(
            voidprocess_configure_working_set(1, WORKING_SET_MODE_APPLY_LIMIT, 0, 64, &mut stage, &mut disposition),
            ERROR_INVALID_PARAMETER
        );
        assert_eq!(
            voidprocess_configure_working_set(1, WORKING_SET_MODE_APPLY_LIMIT, 1024, 0, &mut stage, &mut disposition),
            ERROR_INVALID_PARAMETER
        );
    }

    #[test]
    fn rejects_null_working_set_result_pointers() {
        let mut stage = u32::MAX;
        let mut disposition = u32::MAX;
        assert_eq!(
            voidprocess_configure_working_set(1, WORKING_SET_MODE_REMOVE_LIMIT, 0, 0, std::ptr::null_mut(), &mut disposition),
            ERROR_INVALID_PARAMETER
        );
        assert_eq!(disposition, u32::MAX);
        assert_eq!(
            voidprocess_configure_working_set(1, WORKING_SET_MODE_REMOVE_LIMIT, 0, 0, &mut stage, std::ptr::null_mut()),
            ERROR_INVALID_PARAMETER
        );
    }

    #[test]
    fn working_set_flags_match_the_windows_quota_contract() {
        assert_eq!(PROCESS_SET_QUOTA | PROCESS_QUERY_LIMITED_INFORMATION, 0x1100);
        assert_eq!(QUOTA_LIMITS_HARDWS_MIN_DISABLE | QUOTA_LIMITS_HARDWS_MAX_ENABLE, 0x6);
        assert_eq!(QUOTA_LIMITS_HARDWS_MIN_DISABLE | QUOTA_LIMITS_HARDWS_MAX_DISABLE, 0xA);
    }

    #[test]
    fn windows_x64_process_masks_use_pointer_sized_eight_byte_values() {
        assert_eq!(size_of::<usize>(), 8);
    }

    #[test]
    fn rejects_null_handles_for_priority_and_affinity_calls() {
        assert_eq!(voidprocess_set_priority_class(0, PRIORITY_NORMAL), ERROR_INVALID_HANDLE);
        assert_eq!(voidprocess_get_affinity_mask(0, &mut 1usize, &mut 1usize), ERROR_INVALID_HANDLE);
        assert_eq!(voidprocess_set_affinity_mask(0, 1), ERROR_INVALID_HANDLE);
    }

    #[test]
    fn initializes_affinity_outputs_before_rejecting_a_null_handle() {
        let mut process_mask = usize::MAX;
        let mut system_mask = usize::MAX;

        assert_eq!(
            voidprocess_get_affinity_mask(0, &mut process_mask, &mut system_mask),
            ERROR_INVALID_HANDLE
        );
        assert_eq!(process_mask, 0);
        assert_eq!(system_mask, 0);
    }

    #[test]
    fn accepts_the_exact_dotnet_process_priority_class_values() {
        for priority in [
            PRIORITY_NORMAL,
            PRIORITY_IDLE,
            PRIORITY_HIGH,
            PRIORITY_REALTIME,
            PRIORITY_BELOW_NORMAL,
            PRIORITY_ABOVE_NORMAL,
        ] {
            assert!(is_supported_priority_class(priority));
        }
    }

    #[test]
    fn rejects_unsupported_priority_class_values_before_calling_windows() {
        // 0x400 and 0x800 are deliberately not the .NET BelowNormal/AboveNormal values.
        for priority in [0, 1, 0x200, 0x400, 0x800, u32::MAX] {
            assert_eq!(
                voidprocess_set_priority_class(usize::MAX, priority),
                ERROR_INVALID_PARAMETER
            );
        }
    }

    #[test]
    fn rejects_null_affinity_outputs_and_empty_masks() {
        let mut process_mask = usize::MAX;
        let mut system_mask = usize::MAX;
        assert_eq!(
            voidprocess_get_affinity_mask(1, std::ptr::null_mut(), &mut system_mask),
            ERROR_INVALID_PARAMETER
        );
        assert_eq!(system_mask, usize::MAX);
        assert_eq!(
            voidprocess_get_affinity_mask(1, &mut process_mask, std::ptr::null_mut()),
            ERROR_INVALID_PARAMETER
        );

        assert_eq!(
            voidprocess_set_affinity_mask(usize::MAX, 0),
            ERROR_INVALID_PARAMETER
        );
    }

    #[test]
    fn memory_priority_information_matches_the_windows_abi() {
        assert_eq!(size_of::<ProcessMemoryPriorityInformation>(), 4);
        assert_eq!(core::mem::align_of::<ProcessMemoryPriorityInformation>(), 4);
    }

    #[test]
    fn reports_the_expected_abi_version() {
        assert_eq!(voidprocess_version(), 1);
    }

    #[test]
    fn rejects_null_process_handles_without_calling_windows() {
        assert_eq!(voidprocess_set_memory_priority(0, 2), ERROR_INVALID_HANDLE);
        assert_eq!(voidprocess_trim_working_set(0), ERROR_INVALID_HANDLE);
    }

    #[test]
    fn rejects_memory_priorities_outside_the_windows_range() {
        assert_eq!(voidprocess_set_memory_priority(usize::MAX, 0), ERROR_INVALID_PARAMETER);
        assert_eq!(voidprocess_set_memory_priority(usize::MAX, 6), ERROR_INVALID_PARAMETER);
    }

    #[test]
    fn validates_memory_priority_before_calling_the_operating_system() {
        // A non-null but deliberately invalid handle must not be dereferenced
        // when the requested priority is already invalid.
        assert_eq!(voidprocess_set_memory_priority(1, u32::MAX), ERROR_INVALID_PARAMETER);
    }
}
