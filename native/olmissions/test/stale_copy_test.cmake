# stale_copy_test.cmake - each DLL of a harness run comes from the DLL folder of that run.
#
# CTest starts it with these values:
#   HARNESS   harness.exe
#   FAKE      the folder of the fake Common.dll. It holds only that DLL.
#   SERVER    the fake Server.dll
#   INI       an INI file for "harness script"
# Run 1 copies Common.dll and Server.dll into the test root "script-stale". Run 2 gets a folder
# with only Common.dll. After run 2, the test root must have no Server.dll. Run 3 gets a folder
# with only Server.dll, and it must fail with the reason.
# The script writes only below the folder of harness.exe.

get_filename_component(root "${HARNESS}" DIRECTORY)
set(both "${root}/stale-both")
set(serverOnly "${root}/stale-server")
set(copies "${root}/script-stale/EXE")
file(REMOVE_RECURSE "${both}" "${serverOnly}")
file(MAKE_DIRECTORY "${both}" "${serverOnly}")
file(COPY "${FAKE}/common.dll" "${SERVER}" DESTINATION "${both}")
file(COPY "${SERVER}" DESTINATION "${serverOnly}")

function(run_harness folder result output)
    execute_process(COMMAND "${HARNESS}" script stale "${folder}" "${INI}" RESULT_VARIABLE code OUTPUT_VARIABLE text
                    ERROR_VARIABLE text TIMEOUT 60)
    set(${result} "${code}" PARENT_SCOPE)
    set(${output} "${text}" PARENT_SCOPE)
endfunction()

run_harness("${both}" result output)
if(NOT result STREQUAL "0" OR NOT EXISTS "${copies}/server.dll")
    message(FATAL_ERROR "run 1 with Common.dll and Server.dll failed (${result}):\n${output}")
endif()

run_harness("${FAKE}" result output)
if(NOT result STREQUAL "0")
    message(FATAL_ERROR "run 2 with only Common.dll failed (${result}):\n${output}")
endif()
if(EXISTS "${copies}/server.dll")
    message(FATAL_ERROR "run 2 kept the Server.dll copy of run 1 in ${copies}")
endif()

run_harness("${serverOnly}" result output)
if(result STREQUAL "0" OR NOT output MATCHES "has no Common.dll")
    message(FATAL_ERROR "run 3 with no Common.dll did not fail with the reason (${result}):\n${output}")
endif()
message(STATUS "pass: run 2 deleted the old copy, and run 3 failed with the reason")
