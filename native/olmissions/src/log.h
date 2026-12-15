// log.h - the log file of the plugin and the folders that the plugin uses.
// All code in this file is our own.
#pragma once

#include <cstddef>

namespace ol {

// Finds the folder of this DLL, the log file and the DATA folder of the game. DllMain calls
// it once, before the first log line.
void InitPaths();

// The folder of this DLL, with a backslash at the end.
const char* DllFolder();

// The DATA folder of the game, with a backslash at the end: ..\DATA from the folder of
// common.dll, the folder of the game program. The text is the full path. It is empty when the
// process has no common.dll.
const char* DataFolder();

// Writes one line to DLLS\BIN\olmissions.log: tick count in ms, process id, text. The function
// cuts a line that is longer than the log buffer, and the cut line ends with "...". Each line
// opens, appends and closes the file, so the log survives a crash. The file calls are KERNEL32
// only, so it also works in DllMain.
// The size limit: at the first line of a process, a log of 1 MiB or more replaces
// olmissions.log.old, and the new log starts with a "log older=" line that names that file. The
// plugin does not move the log while the game runs, so the log of one game is in one file.
void Log(const char* format, ...);

// Appends item to the comma list in out, for a log line. When the item does not fit, the list
// ends with "..." and the function returns false, so the caller stops. Each append keeps room
// for that end mark. strcat_s is not used: when the text does not fit, it calls the CRT
// invalid-parameter handler, and in a /MT build that handler ends the game process.
bool AppendLogItem(char* out, size_t size, const char* item);

}  // namespace ol
