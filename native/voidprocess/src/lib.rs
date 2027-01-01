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

#[cfg(test)]
mod tests {
    use super::*;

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
