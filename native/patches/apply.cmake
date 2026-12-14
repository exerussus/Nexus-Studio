# Applies a patch to fetched sources once: cmake -DPATCH=<file> -P apply.cmake (run in the sources' folder).
# Already applied (it reverses cleanly): nothing to do; otherwise it must apply cleanly.
execute_process(COMMAND git apply --ignore-whitespace --reverse --check "${PATCH}" RESULT_VARIABLE applied OUTPUT_QUIET ERROR_QUIET)
if(applied EQUAL 0)
    return()
endif()
execute_process(COMMAND git apply --ignore-whitespace "${PATCH}" RESULT_VARIABLE result)
if(NOT result EQUAL 0)
    message(FATAL_ERROR "patch did not apply: ${PATCH}")
endif()
