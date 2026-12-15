# retail_test.cmake - one CTest entry of olmissions for one game.
#
# CTest starts it with these values:
#   GAME      the game name, the name of the test root of the harness (base or hde)
#   VARIABLE  the environment variable with the game folder (the folder with EXE and DATA)
#   HARNESS   harness.exe
#   PLUGIN    olmissions.dll
#   DATA      the test data folder (the test mods with their mission lists, the test mission and
#             the INI rules file)
# The entry runs "harness run", "harness source-build", "harness long-paths" and then
# "harness retail", each in its own process. The fake Server.dll of the offline modes and the
# retail Server.dll of "retail" have the same module name. Then it checks the INI reader of the
# game with ini_rules_test.cmake.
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
foreach(mode run source-build long-paths retail)
    message(STATUS "harness ${mode} ${GAME}")
    execute_process(COMMAND "${HARNESS}" ${mode} ${GAME} "${dlls}" "${PLUGIN}" "${DATA}"
                    RESULT_VARIABLE result
                    TIMEOUT 120)
    if(NOT result STREQUAL "0")
        list(APPEND failed "${mode} (${result})")
    endif()
endforeach()
# The INI reader of the game gives the expected dump of the INI rules file, as the fake does.
execute_process(COMMAND "${CMAKE_COMMAND}" -D HARNESS=${HARNESS} -D GAME=${GAME} -D DLLS=${dlls} -D DATA=${DATA}
                        -P "${CMAKE_CURRENT_LIST_DIR}/ini_rules_test.cmake"
                RESULT_VARIABLE result)
if(NOT result STREQUAL "0")
    list(APPEND failed "ini rules (${result})")
endif()
if(failed)
    message(FATAL_ERROR "harness failed for ${GAME}: ${failed}")
endif()
