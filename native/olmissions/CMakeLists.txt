# olmissions: the mission plugin for the retail games, and its offline tests.
#
# The retail game loads olmissions.dll from DLLS\BIN through the line
# "DLL = olmissions.dll, olmissions, NORMAL" of the [Initial SP DLLs] list in freelancer.ini.
# The plugin reads the mission list of each mod, DATA\MODS\<mod folder>\ol_missions.ini, and
# starts new missions outside the 14 story slots. The games are 32-bit, so the plugin is a 32-bit DLL. It links the static
# runtime and imports only from KERNEL32.
#
# Build, test and check (Visual Studio 2022 or later with the C++ x86 tools, CMake 3.29 or later):
#   powershell -NoProfile -ExecutionPolicy Bypass -File native\olmissions\build.ps1 -BuildDir <build folder>
# build.ps1 runs the configure, the build, the tests below and the DLL check of
# tools/release_check.py. The same steps by hand:
#   cmake -S native/olmissions -B <build folder> -A Win32
#   cmake --build <build folder> --config Release
# The DLL is <build folder>\Release\olmissions.dll. The build is always a Release build with
# /Brepro: the same source and version give the same DLL bytes, and the DLL holds no PDB path.
#
# Tests:
#   ctest --test-dir <build folder> -C Release --output-on-failure
# olmissions_harness runs "harness run" with the fake Common.dll and the fake Server.dll of the
# build. It needs no game files and never skips, so CI can run it. olmissions_harness_source_build,
# olmissions_harness_long_paths, olmissions_scenarios, olmissions_ini_rules and
# olmissions_harness_root also need no game files.
# olmissions_retail_base and olmissions_retail_hde run the harness with the game DLLs of
# <OPENLANCER_BASE>\EXE and <OPENLANCER_HDE>\EXE, the variables of the retail tests of the repo.
# Each retail entry runs four processes. "harness run", "harness source-build" and
# "harness long-paths" run the offline tests with the Common.dll of the game and a fake
# Server.dll. "harness retail" lets the Server.dll of the game load the plugin. Then the entry checks the INI reader of the game with test/ini_rules_test.cmake.
# The harness copies the game DLLs into a test root below the build folder. It never writes
# into the game folder. A retail entry skips when its variable is not set.
cmake_minimum_required(VERSION 3.29)

# Only the Release configuration exists, so no build of the plugin has debug data.
set(CMAKE_CONFIGURATION_TYPES Release CACHE STRING "olmissions builds only in Release" FORCE)
set(CMAKE_BUILD_TYPE Release CACHE STRING "olmissions builds only in Release" FORCE)

project(olmissions LANGUAGES CXX)

if(NOT MSVC)
    message(FATAL_ERROR "olmissions needs the MSVC compiler, because the game DLLs use its C++ "
                        "names and call conventions.")
endif()
if(NOT CMAKE_SIZEOF_VOID_P EQUAL 4)
    message(FATAL_ERROR "olmissions builds only for x86 (32-bit), because the retail games are "
                        "32-bit. Configure with -A Win32 (or with an x86 developer prompt).")
endif()

set(CMAKE_CXX_STANDARD 17)
set(CMAKE_CXX_STANDARD_REQUIRED ON)
set(CMAKE_CXX_EXTENSIONS OFF)
set(CMAKE_MSVC_RUNTIME_LIBRARY MultiThreaded)
# Only the flags below. The CMake defaults add /GR and /EHsc, which the plugin turns off,
# and a list of Windows libraries. The plugin needs KERNEL32 only.
set(CMAKE_CXX_FLAGS "")
set(CMAKE_CXX_FLAGS_RELEASE "/O2 /DNDEBUG")
set(CMAKE_CXX_STANDARD_LIBRARIES "kernel32.lib")
# The plugin uses no vcpkg package. A vcpkg integration of the machine must not add its
# include folders, its libraries or its copy step to this build.
set(CMAKE_VS_GLOBALS "VcpkgEnabled=false")

# The version resource. A release gives its version text, for example 1.0.0-beta.1+abc1234. When the
# text is empty, the build takes the version of src/Directory.Build.props (VersionPrefix and
# VersionSuffix), as the .NET programs do. The product version is the text. The file version is its
# number part with a fourth part 0 (1.0.0-beta.1 gives 1.0.0.0), so a later release has a higher
# file version. The copyright also comes from src/Directory.Build.props.
set(OLMISSIONS_VERSION "" CACHE STRING
    "The version text of a release. Empty: the version of src/Directory.Build.props.")
set(version_props "${CMAKE_CURRENT_SOURCE_DIR}/../../src/Directory.Build.props")
set_property(DIRECTORY APPEND PROPERTY CMAKE_CONFIGURE_DEPENDS "${version_props}")
file(READ "${version_props}" props_text)
if(NOT props_text MATCHES "<Copyright>([^<\"]+)</Copyright>")
    message(FATAL_ERROR "src/Directory.Build.props has no Copyright.")
endif()
string(STRIP "${CMAKE_MATCH_1}" version_copyright)
set(version_text "${OLMISSIONS_VERSION}")
if(version_text STREQUAL "")
    if(NOT props_text MATCHES "<VersionPrefix>([^<]*)</VersionPrefix>")
        message(FATAL_ERROR "src/Directory.Build.props has no VersionPrefix.")
    endif()
    string(STRIP "${CMAKE_MATCH_1}" version_text)
    if(props_text MATCHES "<VersionSuffix>([^<]*)</VersionSuffix>")
        string(STRIP "${CMAKE_MATCH_1}" version_suffix)
        if(NOT version_suffix STREQUAL "")
            string(APPEND version_text "-${version_suffix}")
        endif()
    endif()
endif()
# Only the characters of a version text, so the text is safe in a C string and in the resource.
if(NOT version_text MATCHES "^([0-9]+)\\.([0-9]+)\\.([0-9]+)([-+][0-9A-Za-z.+-]*)?$")
    message(FATAL_ERROR "The version '${version_text}' is not of the form 1.2.3, 1.2.3-suffix or 1.2.3+commit.")
endif()
set(version_numbers "${CMAKE_MATCH_1},${CMAKE_MATCH_2},${CMAKE_MATCH_3},0")
foreach(number ${CMAKE_MATCH_1} ${CMAKE_MATCH_2} ${CMAKE_MATCH_3})
    if(number GREATER 65535)
        message(FATAL_ERROR "The version '${version_text}' has a part over 65535. A file version cannot hold it.")
    endif()
endforeach()
string(REPLACE "," "." version_file_text "${version_numbers}")
message(STATUS "olmissions version ${version_text}, file version ${version_file_text}")
file(CONFIGURE OUTPUT "${CMAKE_CURRENT_BINARY_DIR}/generated/olmissions_version.h" CONTENT
"// Made by CMakeLists.txt from the version of the build. Do not edit.
#pragma once
#define OLMISSIONS_VERSION_TEXT \"${version_text}\"
#define OLMISSIONS_FILE_VERSION ${version_numbers}
#define OLMISSIONS_FILE_VERSION_TEXT \"${version_file_text}\"
#define OLMISSIONS_COPYRIGHT \"${version_copyright}\"
")

# No C++ exceptions and no RTTI in the DLLs that the game loads.
set(OLMISSIONS_DLL_OPTIONS /W4 /WX /EHs-c- /GR-)

add_library(olmissions SHARED src/olmissions.cpp src/log.cpp src/mission_list.cpp src/mod_order.cpp src/story.cpp
            src/olmissions.def src/olmissions.rc)
target_include_directories(olmissions PRIVATE "${CMAKE_CURRENT_BINARY_DIR}/generated")
target_compile_options(olmissions PRIVATE ${OLMISSIONS_DLL_OPTIONS} /Brepro)
target_compile_definitions(olmissions PRIVATE _HAS_EXCEPTIONS=0)
target_link_options(olmissions PRIVATE /Brepro /DYNAMICBASE /NXCOMPAT)

# The fake Server.dll of the harness. It exports the decorated names that the plugin finds
# and forwards each call to the fake world of the harness.
add_library(fake_server SHARED test/fake_server.cpp)
set_target_properties(fake_server PROPERTIES OUTPUT_NAME server)
target_compile_options(fake_server PRIVATE ${OLMISSIONS_DLL_OPTIONS})
target_compile_definitions(fake_server PRIVATE _HAS_EXCEPTIONS=0)

# The fake Common.dll of the harness. It exports the INI_Reader and FmtStr members that the
# plugin and the harness find, with its own small INI reader behind them. It goes into its own
# folder, <build folder>/fake, because the harness copies every DLL of a DLL folder into its
# test root. The fake folder holds only the fake, so a run copies only the fake. The fake never
# sits next to harness.exe, where the loader could find it before the Common.dll of a game.
add_library(fake_common SHARED test/fake_common.cpp)
set_target_properties(fake_common PROPERTIES
    OUTPUT_NAME common
    RUNTIME_OUTPUT_DIRECTORY_RELEASE "${CMAKE_CURRENT_BINARY_DIR}/fake"
    ARCHIVE_OUTPUT_DIRECTORY_RELEASE "${CMAKE_CURRENT_BINARY_DIR}/fake")
target_include_directories(fake_common PRIVATE src)
target_compile_options(fake_common PRIVATE ${OLMISSIONS_DLL_OPTIONS})
target_compile_definitions(fake_common PRIVATE _HAS_EXCEPTIONS=0)

# harness.exe loads server.dll from its own folder. The plugin, the fake Server.dll and the
# harness go to the same folder.
add_executable(harness
    test/harness.cpp test/harness_core.cpp
    test/test_launch.cpp test/test_saves.cpp test/test_story.cpp test/test_story_order.cpp test/test_gates.cpp
    test/test_link_gates.cpp test/test_jobboard.cpp test/test_lists.cpp test/test_limits.cpp test/test_instances.cpp
    test/test_log.cpp
    test/json.cpp test/scenarios.cpp src/mod_order.cpp)
target_include_directories(harness PRIVATE src)
target_compile_options(harness PRIVATE /W4 /WX /EHsc)
# The harness reads the version resource of the plugin. The plugin itself imports only KERNEL32.
target_link_libraries(harness PRIVATE version)
add_dependencies(harness olmissions fake_server fake_common)

enable_testing()

# The offline tests with no game files: the fake Common.dll and the fake Server.dll.
add_test(NAME olmissions_harness
         COMMAND harness run fake $<TARGET_FILE_DIR:fake_common> $<TARGET_FILE:olmissions>
                 ${CMAKE_CURRENT_SOURCE_DIR}/test/data)
set_tests_properties(olmissions_harness PROPERTIES TIMEOUT 120)

# The same tests in the layout of a source build: the plugin is next to the program and the game
# DLLs in bin. The plugin finds DATA from the folder of common.dll in both layouts.
add_test(NAME olmissions_harness_source_build
         COMMAND harness source-build fake $<TARGET_FILE_DIR:fake_common> $<TARGET_FILE:olmissions>
                 ${CMAKE_CURRENT_SOURCE_DIR}/test/data)
set_tests_properties(olmissions_harness_source_build PROPERTIES TIMEOUT 120)

# The path limits of the game folder, in a deep test root of its own process.
add_test(NAME olmissions_harness_long_paths
         COMMAND harness long-paths fake $<TARGET_FILE_DIR:fake_common> $<TARGET_FILE:olmissions>
                 ${CMAKE_CURRENT_SOURCE_DIR}/test/data)
set_tests_properties(olmissions_harness_long_paths PROPERTIES TIMEOUT 120)

# The shared scenario file of the plugin and OpenLancer Play, with the fake DLLs. It needs no
# game files.
get_filename_component(OLMISSIONS_SCENARIOS "${CMAKE_CURRENT_SOURCE_DIR}/../../tests/parity/olmissions-scenarios.json"
                       ABSOLUTE)
add_test(NAME olmissions_scenarios
         COMMAND harness scenarios fake $<TARGET_FILE_DIR:fake_common> $<TARGET_FILE:olmissions> ${OLMISSIONS_SCENARIOS})
set_tests_properties(olmissions_scenarios PROPERTIES TIMEOUT 120)

# The fake Common.dll reads the INI rules file as the Common.dll of the games does.
add_test(NAME olmissions_ini_rules
         COMMAND ${CMAKE_COMMAND}
                 -D HARNESS=$<TARGET_FILE:harness>
                 -D GAME=fake
                 -D DLLS=$<TARGET_FILE_DIR:fake_common>
                 -D DATA=${CMAKE_CURRENT_SOURCE_DIR}/test/data
                 -P ${CMAKE_CURRENT_SOURCE_DIR}/test/ini_rules_test.cmake)
set_tests_properties(olmissions_ini_rules PROPERTIES TIMEOUT 120)

# Each DLL of a run comes from the DLL folder of that run: the harness deletes the copies of an
# earlier run, and it stops when the DLL folder has no Common.dll.
add_test(NAME olmissions_harness_root
         COMMAND ${CMAKE_COMMAND}
                 -D HARNESS=$<TARGET_FILE:harness>
                 -D FAKE=$<TARGET_FILE_DIR:fake_common>
                 -D SERVER=$<TARGET_FILE:fake_server>
                 -D INI=${CMAKE_CURRENT_SOURCE_DIR}/test/data/MISSIONS/olplugin/olt01.ini
                 -P ${CMAKE_CURRENT_SOURCE_DIR}/test/stale_copy_test.cmake)
set_tests_properties(olmissions_harness_root PROPERTIES TIMEOUT 200)

# One entry for each game. The game name names the test root of the harness.
foreach(game base hde)
    string(TOUPPER "OPENLANCER_${game}" variable)
    # The game code can read the user folders. Each entry gets its own empty folders.
    set(home "${CMAKE_CURRENT_BINARY_DIR}/home-${game}")
    file(MAKE_DIRECTORY "${home}/AppData/Roaming" "${home}/AppData/Local")
    file(TO_NATIVE_PATH "${home}" home_native)
    add_test(NAME olmissions_retail_${game}
             COMMAND ${CMAKE_COMMAND}
                     -D GAME=${game}
                     -D VARIABLE=${variable}
                     -D HARNESS=$<TARGET_FILE:harness>
                     -D PLUGIN=$<TARGET_FILE:olmissions>
                     -D DATA=${CMAKE_CURRENT_SOURCE_DIR}/test/data
                     -P ${CMAKE_CURRENT_SOURCE_DIR}/test/retail_test.cmake)
    set_tests_properties(olmissions_retail_${game} PROPERTIES
        SKIP_RETURN_CODE 77
        TIMEOUT 300
        ENVIRONMENT "USERPROFILE=${home_native};APPDATA=${home_native}\\AppData\\Roaming;LOCALAPPDATA=${home_native}\\AppData\\Local")
endforeach()
