/*
 Copyright (c) 2021-2023. Sylvain Guillet (sylvain.guillet@tutamail.com)
 */
#ifndef SOLAR_SYSTEM_KERNELS_H
#define SOLAR_SYSTEM_KERNELS_H

#include <string>

namespace IO::Astrodynamics::Kernels
{
	/**
	 * @brief Loads and unloads kernels. Every load and unload of the library first unloads the SPKs, CKs, binary PCKs and
	 * EKs whose file, named by an absolute path, was deleted since their load (#668, second round): KEEPER's unload of a
	 * binary kernel opens the other loaded kernels of its kind again, and a deleted one would stay open in SPICE for good.
	 * The existence of the file is tested only for a name SPICE holds as an absolute path. A name SPICE holds relative to the
	 * working directory, whether a meta-kernel's KERNELS_TO_LOAD or a direct C++ caller of LoadKernelsProxy gave it, is left
	 * to SPICE whether its file was deleted or not, since after a change of working directory the name no longer tells.
	 * KEEPER's own reopening of such a kernel, after the unload of another kernel of its kind, then fails with
	 * SPICE(FILENOTFOUND) once the working directory changed or the file was deleted (the .NET layer always passes full
	 * paths; fourth round of #668).
	 */
	class KernelsLoader final
	{
    public :
        static void Load(const std::string& path);
        static void Unload(const std::string& path);

        /**
         * @brief Unloads one file by the name SPICE holds it under (unload_c), after the deleted binary kernels. The kernel
         * objects (Kernel, whose destructor unloads its file) and the writers of SPKs and CKs unload through it
         */
        static void UnloadFile(const std::string& path);

        /**
         * @brief Unloads every load of one file, after the deleted binary kernels: unload_c of each name KEEPER holds that
         * resolves through the file (ResolvesThrough), until KEEPER holds none, stopping at a failure, which is left
         * signalled. furnsh_c of a file already loaded adds an entry of the same handle to KEEPER, and each unload_c removes
         * one, so that a single unload of a file loaded twice (by the caller and by a kernel object, or twice by the caller)
         * left it loaded, and a load under a symbolic link to the file was not found by its name: the writers of SPKs and
         * CKs, which replace a file, unload it this way (#706 and its review: before, a load left in KEEPER held the replaced
         * file, deleted but open, and SPICE went on reading its data)
         */
        static void UnloadEveryLoad(const std::string& path);

        /**
         * @brief Whether a kernel name SPICE holds resolves through a file a writer replaces: the same string, or an absolute
         * name whose symbolic links, followed one at a time, reach the file's entry in its directory (the links of the
         * directories resolved, its own name kept), so that the name names the new file once the entry is replaced. A hard
         * link to the file, the file a symbolic link given as the path names, a relative name other than the path and a name
         * the file system cannot resolve do not (review of #706)
         */
        static bool ResolvesThrough(const std::string& name, const std::string& path);

        /**
         * @brief Whether SPICE holds a file: a name KEEPER holds (kdata_c, every kind, a meta-kernel and the files it names
         * included) that resolves through it (ResolvesThrough), the rule of UnloadEveryLoad, read only: nothing is unloaded,
         * the deleted binary kernels included. A relative name other than the path, a hard link and the file a symbolic link
         * given as the path names are not found, as for the unload. A failure of kdata_c is left signalled. The .NET layer
         * refuses to write over a held file (decision 102 of #668, decided by S. Guillet, 2026-11-25: its registry lists a
         * meta-kernel, not the files it names)
         */
        static bool Holds(const std::string& path);

        /**
         * @brief Why a regular file is not handed to furnsh_c, empty when it is (#941, decided by S. Guillet, 2026-12-08):
         * a file the process cannot open for reading, or one that begins with the ID word of a binary kernel (DAF/, DAS/,
         * NAIF/DAF, NAIF/DAS, NAIF/NIP) and holds fewer than the 1024 bytes of its file record. furnsh_c hands such a file to
         * GETFAT, which first asks the handle manager whether it is already loaded (ZZDDHFNH, ZZDDHF2H): ZZDDHF2H fails to open
         * it or to read its identity (ZZDDHMNM, ZZDDHPPF) and signals an error, which GETFAT does not check: its GETLUN
         * returns at once in RETURN mode without setting the logical unit, and its Fortran OPEN and CLOSE run on that unset
         * unit (CSPICE N0067, measured with a debugger on the library's cspice.a: 100 to 900 bytes of an SPK, a PCK, a
         * NAIF/DAF and a NAIF/NIP word, and a file of mode 000 of any size; a file of 1024 bytes or more, and a DAS of 700
         * bytes, did not leave the error pending). Where the stack holds the unit of another loaded DAF, f2c's OPEN
         * disconnects it to open the file there and the CLOSE closes it, while the handle manager still maps its handle to the
         * unit: every later read of that kernel makes f2c open its default file fort.<unit>, empty, in the working directory,
         * SPICE(DAFFRNOTFOUND) "File record not found for file handle <n>" for the life of the process. No DAF or DAS is
         * shorter than its file record, so the DAS words, which share its layout, are refused too. LoadPath refuses such a
         * file, and the SPK and CK writers do not load such a target before they replace it. A file a meta-kernel's
         * KERNELS_TO_LOAD names is loaded by CSPICE itself and not seen here (a known limitation)
         */
        static std::string Refusal(const std::string& path);
	};
}

#endif // !SOLAR_SYSTEM_KERNELS_H
