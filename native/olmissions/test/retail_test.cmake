# retail_test.cmake - one CTest entry of olmissions for one game.
#
# CTest starts it with these values:
#   GAME      the game name, the name of the test root of the harness (base or hde)
#   VARIABLE  the environment variable with the game folder (the folder with EXE and DATA)
#   HARNESS   harness.exe
#   PLUGIN    olmissions.dll
#   DATA      the test data folder (the test mods with their mission lists, and the test mission)
# The entry runs "harness run" and then "harness retail" in two processes, because the fake
# Server.dll of "run" and the retail Server.dll of "retail" have the same module name.
# Exit code 77 tells CTest to skip the entry: the variable is not set.

set(folder "$ENV{${VARIABLE}}")
if(folder STREQUAL "")
    message(STATUS "skip: the variable ${VARIABLE} is not set, so no ${GAME} game DLLs are available")
    cmake_language(EXIT 77)
endif()
file(TO_CMAKE_PATH "${folder}" folder)
set(dlls "${folder}/EXE")
if(NOT EXISTS "${dlls}/Common.dll" OR NOT EXISTS "${dlls}/Server.dll")
    message(FATAL_ERROR "${VARIABLE} names no game: ${dlls} has no Common.dll and Server.dll")
endif()

set(failed "")
foreach(mode run retail)
    message(STATUS "harness ${mode} ${GAME}")
    execute_process(COMMAND "${HARNESS}" ${mode} ${GAME} "${dlls}" "${PLUGIN}" "${DATA}"
                    RESULT_VARIABLE result
                    TIMEOUT 120)
    if(NOT result STREQUAL "0")
        list(APPEND failed "${mode} (${result})")
    endif()
endforeach()
if(failed)
    message(FATAL_ERROR "harness failed for ${GAME}: ${failed}")
endif()
