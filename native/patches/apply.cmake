# Applies a patch to fetched sources: cmake -DPATCH=<file> -P apply.cmake (run in the sources' folder, a git clone).
# The sources go back to the pinned commit first, so a changed patch replaces the old one instead of stacking on it.
# The patch step runs again when the patch changes: its hash is part of the step's command (see native/CMakeLists.txt).
execute_process(COMMAND git checkout -- . RESULT_VARIABLE result)
if(NOT result EQUAL 0)
    message(FATAL_ERROR "could not restore the pinned sources before patching: ${PATCH}")
endif()
execute_process(COMMAND git apply --ignore-whitespace "${PATCH}" RESULT_VARIABLE result)
if(NOT result EQUAL 0)
    message(FATAL_ERROR "patch did not apply: ${PATCH}")
endif()
