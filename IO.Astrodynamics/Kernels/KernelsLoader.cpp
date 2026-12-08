/*
 Copyright (c) 2021-2023. Sylvain Guillet (sylvain.guillet@tutamail.com)
 */
#include <KernelsLoader.h>
#include<cstring>
#include<filesystem>
#include<fstream>
#include<vector>
#include<SpiceUsr.h>
#include <SDKException.h>

namespace
{
    // The lengths of the strings kdata_c writes: a file name of FURNSH holds 255 characters
    constexpr SpiceInt FileLength{256};
    constexpr SpiceInt TypeLength{32};

    // Whether the file of a loaded kernel no longer exists, its name taken as SPICE holds it. A name the file system cannot
    // test counts as existing, so that nothing is unloaded on a doubt, and so does a relative name, whether a meta-kernel's
    // KERNELS_TO_LOAD or a direct C++ caller of LoadKernelsProxy gave it: it is relative to the working directory of its
    // load, which may have changed since, so that the name no longer tells whether the file SPICE holds open was deleted
    // (review of the second round of #668). Such a kernel is left to SPICE, deleted or not: KEEPER's own reopening of it,
    // after the unload of another kernel of its kind, fails with SPICE(FILENOTFOUND) once the working directory changed or
    // the file was deleted (fourth round of #668). The .NET layer loads by full path
    bool WasDeleted(const char *file)
    {
        std::error_code error;
        if (!std::filesystem::path(file).is_absolute())
        {
            return false;
        }
        bool exists = std::filesystem::exists(file, error);
        return !error && !exists;
    }

    // Closes a binary kernel by its handle through its subsystem, true for the kinds the library closes this way
    bool CloseByHandle(const char *type, SpiceInt handle)
    {
        if (std::strcmp(type, "SPK") == 0) spkuef_c(handle);
        else if (std::strcmp(type, "CK") == 0) ckupf_c(handle);
        else if (std::strcmp(type, "PCK") == 0) pckuof_c(handle);
        else if (std::strcmp(type, "EK") == 0) ekuef_c(handle);
        else return false;
        return true;
    }

    // Whether the failure SPICE signals is a kernel file that does not exist: the reopening of another deleted kernel
    bool FailedOnAMissingFile()
    {
        if (!failed_c()) return false;
        SpiceChar message[42]{};
        getmsg_c("SHORT", sizeof(message), message);
        return std::strcmp(message, "SPICE(FILENOTFOUND)") == 0;
    }

    /**
     * Unloads every SPK, CK, binary PCK and EK whose file was deleted since its load (#668, second round). KEEPER's UNLOAD
     * opens again the other loaded kernels of the kind it unloads (unload_c --> UNLOAD --> SPKLEF, CKLPF, PCKLOF, EKLEF):
     * for a deleted file, DAFOPR fails before the subsystem touches its table, so the file stays open in the DAF and
     * subsystem tables while KEEPER stores the handle 0 for it. From then on neither its unload nor kclear_c closes it
     * (measured for SPKs, CKs and PCKs; the EK not measured). Once CSPICE's handle manager has released its logical unit
     * (more than 23 in use), the searches that reach it fail to reconnect it (SPICE(FILEOPENFAIL)): for a PCK every IAU
     * frame, for a CK the reads of epochs not already read; for an SPK the reads of the Moon, L1, L2 and Mars after 25 more
     * DAFs did not fail in the measured layout, the orphan handle staying open (CSPICE N0067). Only native code holds the
     * handle, so the kernels are first closed by the handle KEEPER still holds, then dropped from KEEPER by unload_c, whose
     * reopening of the remaining kernels of the kind fails, as expected, on the next deleted file, already closed; the last
     * unload_c reopens every remaining kernel of the kind in load order, which restores their precedence. A DSK is left to
     * KEEPER: its subsystem has no public routine that closes it by handle. A kernel SPICE holds under a relative name is left
     * to KEEPER too (WasDeleted). Every unload_c of a binary kernel by the library runs after it (KernelsLoader::UnloadFile):
     * the native writers unload the file they replace and, through their kernel object, the file they wrote, each an SPK or
     * CK unload that opens the others again (review of the second round of #668). That reopening still fails on a kernel left
     * to KEEPER (a relative name) whose file was deleted: the writer proxies destroy their kernel object before their last
     * failed_c() check and report it (fourth round of #668), and the writers stop before removing a file they replace whose
     * unload failed, which is then kept as it was (review of the fourth round). The unloads of the text kernels the
     * library writes (frames, instruments, clocks) open no binary kernel again.
     */
    void UnloadDeletedBinaryKernels()
    {
        SpiceInt count{};
        ktotal_c("ALL", &count);
        std::vector<std::string> deleted;
        for (SpiceInt i = 0; i < count && !failed_c(); ++i)
        {
            SpiceChar file[FileLength]{};
            SpiceChar type[TypeLength]{};
            SpiceChar source[FileLength]{};
            SpiceInt handle{};
            SpiceBoolean found{};
            kdata_c(i, "ALL", FileLength, TypeLength, FileLength, file, type, source, &handle, &found);
            if (!found || handle == 0 || !WasDeleted(file))
            {
                continue;
            }

            if (CloseByHandle(type, handle))
            {
                deleted.emplace_back(file);
            }
        }

        for (const auto &file: deleted)
        {
            if (failed_c()) return;
            unload_c(file.c_str());
            if (FailedOnAMissingFile())
            {
                reset_c();
            }
        }
    }

    // The length of a DAF or DAS record, the file record a binary kernel begins with (DAF and DAS Required Reading)
    constexpr std::uintmax_t RecordBytes{1024};

    /**
     * The ID word a file begins with when it is a binary kernel shorter than its file record, empty otherwise (#941,
     * decided by S. Guillet, 2026-12-08). furnsh_c hands such a file to GETFAT, which first asks the handle manager whether
     * it is already loaded (ZZDDHFNH, ZZDDHF2H): ZZDDHF2H reads the identity of the file (ZZDDHMNM, ZZDDHPPF), fails on a
     * DAF shorter than a record and signals an error, which GETFAT does not check: its GETLUN returns at once in RETURN mode
     * without setting the logical unit, and its Fortran OPEN and CLOSE run on that unset unit (CSPICE N0067, measured with a
     * debugger on the library's cspice.a: 100 to 900 bytes of an SPK, a PCK and a NAIF/DAF word; a file of 1024 bytes or
     * more, and a DAS of 700 bytes, did not leave the error pending). Where the stack holds the unit of another loaded DAF,
     * f2c's OPEN disconnects it to open the file there and the CLOSE closes it, while the handle manager still maps its
     * handle to the unit: every later read of that kernel makes f2c open its default file fort.<unit>, empty, in the working
     * directory, SPICE(DAFFRNOTFOUND) "File record not found for file handle <n>" for the life of the process. No DAF or
     * DAS is shorter than its file record, so the file is refused before CSPICE reads it, the DAS words included, which
     * share the layout of the record. A file a meta-kernel's KERNELS_TO_LOAD names is loaded by CSPICE itself and not seen
     * here (a known limitation)
     */
    std::string TruncatedBinaryKernelIdWord(const std::string &path)
    {
        std::error_code error;
        const auto size = std::filesystem::file_size(path, error);
        if (error || size >= RecordBytes)
        {
            return {};
        }

        std::ifstream file(path, std::ios::binary);
        char word[8]{};
        file.read(word, sizeof(word));
        std::string id(word, static_cast<std::size_t>(file.gcount()));
        for (const char *prefix: {"DAF/", "DAS/", "NAIF/DAF", "NAIF/DAS"})
        {
            if (id.rfind(prefix, 0) == 0)
            {
                id.erase(id.find_last_not_of(std::string(" \0", 2)) + 1);
                return id;
            }
        }
        return {};
    }

    void LoadPath(const std::string &path)
    {
        if (std::filesystem::is_regular_file(path))
        {
            if (const auto id = TruncatedBinaryKernelIdWord(path); !id.empty())
            {
                throw IO::Astrodynamics::Exception::SDKException(
                    "The file " + path + " begins with the ID word '" + id + "' of a binary kernel but holds " +
                    std::to_string(std::filesystem::file_size(path)) + " bytes, fewer than its file record of " +
                    std::to_string(RecordBytes) + " bytes: it is not loaded (a truncated or corrupt kernel; CSPICE's load " +
                    "of such a file can close the logical unit of another loaded kernel, #941)");
            }
            unload_c(path.c_str());
            furnsh_c(path.c_str());
        } else if (std::filesystem::is_directory(path))
        {
            for (const auto &entry: std::filesystem::directory_iterator(path))
            {
                LoadPath(entry.path().string());
            }
        }
    }

    // A directory is walked as it is now; any other path is handed to SPICE by its name, whether it still exists or not:
    // unload_c unloads a file by the name it was loaded under, and does nothing for a name it does not hold
    void UnloadPath(const std::string &path)
    {
        std::error_code error;
        if (std::filesystem::is_directory(path, error))
        {
            for (const auto &entry: std::filesystem::directory_iterator(path))
            {
                UnloadPath(entry.path().string());
            }
        } else
        {
            unload_c(path.c_str());
        }
    }
}

void IO::Astrodynamics::Kernels::KernelsLoader::Load(const std::string &path)
{
    UnloadDeletedBinaryKernels();
    LoadPath(path);
}

void IO::Astrodynamics::Kernels::KernelsLoader::Unload(const std::string &path)
{
    UnloadDeletedBinaryKernels();
    UnloadPath(path);
}

void IO::Astrodynamics::Kernels::KernelsLoader::UnloadFile(const std::string &path)
{
    UnloadDeletedBinaryKernels();
    unload_c(path.c_str());
}

void IO::Astrodynamics::Kernels::KernelsLoader::UnloadEveryLoad(const std::string &path)
{
    UnloadDeletedBinaryKernels();
    SpiceInt count{};
    ktotal_c("ALL", &count);
    // At most one unload per entry KEEPER holds: each unload_c removes one entry of the name, and the list is read again
    // after each, its order changed
    for (SpiceInt unloads = 0; unloads <= count && !failed_c(); ++unloads)
    {
        std::string found;
        SpiceInt total{};
        ktotal_c("ALL", &total);
        for (SpiceInt i = 0; i < total && !failed_c(); ++i)
        {
            SpiceChar file[FileLength]{};
            SpiceChar type[TypeLength]{};
            SpiceChar source[FileLength]{};
            SpiceInt handle{};
            SpiceBoolean held{};
            kdata_c(i, "ALL", FileLength, TypeLength, FileLength, file, type, source, &handle, &held);
            if (held && ResolvesThrough(file, path))
            {
                found = file;
                break;
            }
        }

        if (failed_c() || found.empty())
        {
            return;
        }
        unload_c(found.c_str());
    }
}

bool IO::Astrodynamics::Kernels::KernelsLoader::Holds(const std::string &path)
{
    SpiceInt total{};
    ktotal_c("ALL", &total);
    for (SpiceInt i = 0; i < total && !failed_c(); ++i)
    {
        SpiceChar file[FileLength]{};
        SpiceChar type[TypeLength]{};
        SpiceChar source[FileLength]{};
        SpiceInt handle{};
        SpiceBoolean held{};
        kdata_c(i, "ALL", FileLength, TypeLength, FileLength, file, type, source, &handle, &held);
        if (held && !failed_c() && ResolvesThrough(file, path))
        {
            return true;
        }
    }
    return false;
}

bool IO::Astrodynamics::Kernels::KernelsLoader::ResolvesThrough(const std::string &name, const std::string &path)
{
    if (name == path)
    {
        return true;
    }

    std::error_code error;
    const std::filesystem::path target(path);
    std::filesystem::path current(name);
    if (!current.is_absolute() || !target.has_filename())
    {
        return false;
    }

    // The entry the writer replaces: its directory with every link resolved, its own name kept
    const auto entry = std::filesystem::weakly_canonical(std::filesystem::absolute(target, error).parent_path(), error) /
                       target.filename();
    if (error)
    {
        return false;
    }

    // The entries the name passes through, one link at a time: each the directory of the step resolved and the name of the
    // step, up to 40 links (the SYMLOOP_MAX of POSIX is at least 8; Linux follows 40)
    for (int links = 0; links <= 40; ++links)
    {
        current = current.lexically_normal();
        if (!current.has_filename())
        {
            return false;
        }
        const auto step = std::filesystem::canonical(current.parent_path(), error) / current.filename();
        if (error)
        {
            return false;
        }
        if (step == entry)
        {
            return true;
        }
        if (!std::filesystem::is_symlink(step, error) || error)
        {
            return false;
        }
        const auto link = std::filesystem::read_symlink(step, error);
        if (error)
        {
            return false;
        }
        current = link.is_absolute() ? link : step.parent_path() / link;
    }
    return false;
}
