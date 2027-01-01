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

#[cfg(test)]
mod tests {
    use super::*;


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
