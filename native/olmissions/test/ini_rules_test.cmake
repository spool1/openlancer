# ini_rules_test.cmake - the INI reader of one Common.dll reads test/data/ini_rules.ini as
# test/data/ini_rules.txt tells.
#
# The fake Common.dll copies the rules of the INI reader of the games. The entry
# olmissions_ini_rules checks the fake in each build, also in CI. Each retail entry checks the
# Common.dll of its game with the same expected dump. So a change of the fake that breaks a
# rule fails in CI, and the retail entries prove that the expected dump is true for the games.
#
# Values:
#   HARNESS   harness.exe
#   GAME      the game name, the name of the test root of the harness
#   DLLS      the folder with the Common.dll
#   DATA      the test data folder

execute_process(COMMAND "${HARNESS}" script ${GAME} "${DLLS}" "${DATA}/ini_rules.ini"
                RESULT_VARIABLE result OUTPUT_VARIABLE output ERROR_VARIABLE output TIMEOUT 60)
if(NOT result STREQUAL "0")
    message(FATAL_ERROR "harness script ${GAME} failed (${result}):\n${output}")
endif()
string(REPLACE "\r\n" "\n" output "${output}")
string(FIND "${output}" "(before the first header)" start)
if(start LESS 0)
    message(FATAL_ERROR "harness script ${GAME} gave no dump:\n${output}")
endif()
string(SUBSTRING "${output}" ${start} -1 dump)
file(READ "${DATA}/ini_rules.txt" expected)
string(REPLACE "\r\n" "\n" expected "${expected}")
if(NOT dump STREQUAL expected)
    message(FATAL_ERROR "The INI reader of ${DLLS}/Common.dll does not give test/data/ini_rules.txt. Its dump:\n${dump}")
endif()
message(STATUS "pass: the INI reader of ${GAME} gives the expected dump of ini_rules.ini")
