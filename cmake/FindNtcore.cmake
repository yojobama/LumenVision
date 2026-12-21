#[[
  Finds WPILib's ntcore, wpiutil and wpinet (and, in WPILib 2027, datalog, which ntcore needs at runtime) and exposes them as one
  interface target, Ntcore::ntcore, which links them on every platform.

  Both header layouts are accepted: WPILib 2027 (<wpi/nt/ntcore_cpp.hpp>, namespace wpi::nt) and 2026 (<ntcore_cpp.h>, namespace nt).
  LumenCore's sources target the 2027 API only; the 2026 layout is kept so the finder still locates an older tree and reports it clearly.


  Variables consulted (all optional):
    WPILIB_ROOT   - root of an unpacked WPILib tree (include/ and lib|bin/); on Linux /usr/local
                    is normally enough

  Provides:
    Ntcore::ntcore        - INTERFACE target: include dirs + ntcore, wpiutil, wpinet all linked
    NTCORE_FOUND
]]

find_path(NTCORE_INCLUDE_DIR
    NAMES wpi/nt/ntcore_cpp.hpp ntcore_cpp.h
    HINTS "${WPILIB_ROOT}/include"
)

find_path(WPINET_INCLUDE_DIR
    NAMES wpi/net/uv/Loop.hpp wpinet/uv/Loop.h
    HINTS "${WPILIB_ROOT}/include"
)

find_path(WPIUTIL_INCLUDE_DIR
    NAMES wpi/util/json.hpp wpi/json.h
    HINTS "${WPILIB_ROOT}/include"
)

# On Windows find_library returns the import .lib; the runtime .dll is derived from it below
find_library(NTCORE_LIBRARY   NAMES ntcore   HINTS "${WPILIB_ROOT}/lib" "${WPILIB_ROOT}/bin")
find_library(WPIUTIL_LIBRARY  NAMES wpiutil  HINTS "${WPILIB_ROOT}/lib" "${WPILIB_ROOT}/bin")
find_library(WPINET_LIBRARY   NAMES wpinet   HINTS "${WPILIB_ROOT}/lib" "${WPILIB_ROOT}/bin")
# WPILib 2027 split the data logger out of wpiutil; ntcore loads it at run time (absent from 2026 trees)
find_library(DATALOG_LIBRARY  NAMES datalog  HINTS "${WPILIB_ROOT}/lib" "${WPILIB_ROOT}/bin")

include(FindPackageHandleStandardArgs)
find_package_handle_standard_args(Ntcore
    REQUIRED_VARS NTCORE_LIBRARY WPIUTIL_LIBRARY WPINET_LIBRARY
                   NTCORE_INCLUDE_DIR WPINET_INCLUDE_DIR WPIUTIL_INCLUDE_DIR
)

if(NTCORE_FOUND AND NOT TARGET Ntcore::ntcore)
    if(WIN32)
        # Real SHARED IMPORTED targets so $<TARGET_RUNTIME_DLLS:...> can find each .dll
        set(_ntcore_libs NTCORE WPINET WPIUTIL)
        if(DATALOG_LIBRARY)
            list(APPEND _ntcore_libs DATALOG)
        endif()
        foreach(_lib ${_ntcore_libs})
            get_filename_component(_dir "${${_lib}_LIBRARY}" DIRECTORY)
            get_filename_component(_name "${${_lib}_LIBRARY}" NAME_WE)
            add_library(Ntcore::${_lib} SHARED IMPORTED)
            set_target_properties(Ntcore::${_lib} PROPERTIES
                IMPORTED_IMPLIB "${${_lib}_LIBRARY}"
                IMPORTED_LOCATION "${_dir}/${_name}.dll"
            )
        endforeach()
        add_library(Ntcore::ntcore INTERFACE IMPORTED)
        foreach(_lib ${_ntcore_libs})
            target_link_libraries(Ntcore::ntcore INTERFACE Ntcore::${_lib})
        endforeach()
    else()
        add_library(Ntcore::ntcore INTERFACE IMPORTED)
        # ntcore depends on wpiutil/wpinet, so they must follow it on the link line
        target_link_libraries(Ntcore::ntcore INTERFACE
            "${NTCORE_LIBRARY}" "${WPINET_LIBRARY}" "${WPIUTIL_LIBRARY}"
        )
        if(DATALOG_LIBRARY)
            target_link_libraries(Ntcore::ntcore INTERFACE "${DATALOG_LIBRARY}")
        endif()
    endif()
    target_include_directories(Ntcore::ntcore INTERFACE
        "${NTCORE_INCLUDE_DIR}" "${WPINET_INCLUDE_DIR}" "${WPIUTIL_INCLUDE_DIR}"
    )
endif()

mark_as_advanced(
    NTCORE_INCLUDE_DIR WPINET_INCLUDE_DIR WPIUTIL_INCLUDE_DIR
    NTCORE_LIBRARY WPIUTIL_LIBRARY WPINET_LIBRARY DATALOG_LIBRARY
)
