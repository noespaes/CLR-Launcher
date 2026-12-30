"""Build the cosmetic CLR Visuals Fabric mod jar for MC 26.3 and install it locally."""
import glob
import os
import shutil
import subprocess
import zipfile

HERE = os.path.dirname(os.path.abspath(__file__))
ROOT = os.path.abspath(os.path.join(HERE, "..", ".."))
GD = os.path.join(os.environ.get("APPDATA", ""), "CLRLauncher", "minecraft")
JDK_BIN = os.path.join(os.environ.get("TEMP", r"C:\Users\Admin\AppData\Local\Temp"),
                       "opencode", "jdk25", "jdk-25.0.5.1+2", "bin")
LIBS = os.path.join(GD, "libraries")


def one(pattern):
    hits = glob.glob(pattern)
    if not hits:
        raise SystemExit("missing library: " + pattern)
    return hits[0]


def classpath():
    cp = [os.path.join(GD, "versions", "fabric-loader-0.20.1-26.3",
                       "fabric-loader-0.20.1-26.3.jar")]
    cp += glob.glob(os.path.join(os.environ.get("TEMP", ""), "opencode", "fapi_jars", "*.jar"))
    # Include all launcher-provided libraries (fastutil, brigadier, jspecify, JOML, ...)
    cp += sorted(set(glob.glob(os.path.join(LIBS, "**", "*.jar"), recursive=True)))
    return ";".join(cp)


def main():
    src = glob.glob(os.path.join(HERE, "src", "main", "java", "**", "*.java"), recursive=True)
    out = os.path.join(HERE, "build", "classes")
    shutil.rmtree(out, ignore_errors=True)
    os.makedirs(out, exist_ok=True)
    cmd = [os.path.join(JDK_BIN, "javac.exe"), "-cp", classpath(), "-d", out] + src
    r = subprocess.run(cmd, capture_output=True, text=True, encoding="utf-8", errors="replace")
    if r.returncode != 0:
        print(r.stdout, r.stderr)
        raise SystemExit("javac failed: " + str(r.returncode))

    jar_path = os.path.join(HERE, "build", "clr-visuals-1.0.4.jar")
    with zipfile.ZipFile(jar_path, "w", zipfile.ZIP_DEFLATED) as z:
        z.write(os.path.join(HERE, "src", "main", "resources", "fabric.mod.json"), "fabric.mod.json")
        for root, _, files in os.walk(out):
            for f in files:
                if f.endswith(".class"):
                    full = os.path.join(root, f)
                    z.write(full, os.path.relpath(full, out).replace("\\", "/"))
    print("BUILT", jar_path, os.path.getsize(jar_path))

    assets_mods = os.path.join(ROOT, "src", "CLR.Launcher", "Assets", "Mods")
    os.makedirs(assets_mods, exist_ok=True)
    shutil.copy2(jar_path, os.path.join(assets_mods, "clr-visuals-1.0.4.jar"))
    live_mods = os.path.join(GD, "mods")
    if os.path.isdir(live_mods):
        shutil.copy2(jar_path, os.path.join(live_mods, "clr-visuals-1.0.4.jar"))
    print("INSTALLED")


if __name__ == "__main__":
    main()
