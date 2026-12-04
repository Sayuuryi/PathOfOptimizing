using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;

namespace Otimizador.Motor;

// Textos do Lua são UTF-8 (o lua51.dll do PoB abre arquivos com caminho UTF-8)
// Usa o lua51.dll do próprio PoB para que lua-utf8 e lzip dele funcionem
internal static unsafe class Lua
{
    public const int GlobalsIndex = -10002;
    public const int TipoNil = 0;
    public const int TipoString = 4;

    private static IntPtr _dll;

    public static void Carregar(string pastaPob)
    {
        _dll = NativeLibrary.Load(Path.Combine(pastaPob, "lua51.dll"));
        NativeLibrary.SetDllImportResolver(Assembly.GetExecutingAssembly(), (nome, _, _) =>
            nome == "lua51" ? _dll : IntPtr.Zero);
    }

    [DllImport("lua51", CallingConvention = CallingConvention.Cdecl)] public static extern IntPtr luaL_newstate();
    [DllImport("lua51", CallingConvention = CallingConvention.Cdecl)] public static extern void luaL_openlibs(IntPtr L);
    [DllImport("lua51", CallingConvention = CallingConvention.Cdecl)] public static extern int luaL_loadbuffer(IntPtr L, byte* buf, nuint tam, [MarshalAs(UnmanagedType.LPUTF8Str)] string nome);
    [DllImport("lua51", CallingConvention = CallingConvention.Cdecl)] public static extern int lua_pcall(IntPtr L, int nargs, int nresults, int errfunc);
    [DllImport("lua51", CallingConvention = CallingConvention.Cdecl)] public static extern IntPtr lua_tolstring(IntPtr L, int idx, out nuint tam);
    [DllImport("lua51", CallingConvention = CallingConvention.Cdecl)] public static extern void lua_pushlstring(IntPtr L, byte* s, nuint tam);
    [DllImport("lua51", CallingConvention = CallingConvention.Cdecl)] public static extern void lua_pushcclosure(IntPtr L, delegate* unmanaged[Cdecl]<IntPtr, int> fn, int n);
    [DllImport("lua51", CallingConvention = CallingConvention.Cdecl)] public static extern void lua_setfield(IntPtr L, int idx, [MarshalAs(UnmanagedType.LPUTF8Str)] string k);
    [DllImport("lua51", CallingConvention = CallingConvention.Cdecl)] public static extern void lua_getfield(IntPtr L, int idx, [MarshalAs(UnmanagedType.LPUTF8Str)] string k);
    [DllImport("lua51", CallingConvention = CallingConvention.Cdecl)] public static extern void lua_settop(IntPtr L, int idx);
    [DllImport("lua51", CallingConvention = CallingConvention.Cdecl)] public static extern int lua_gettop(IntPtr L);
    [DllImport("lua51", CallingConvention = CallingConvention.Cdecl)] public static extern int lua_type(IntPtr L, int idx);
    [DllImport("lua51", CallingConvention = CallingConvention.Cdecl)] public static extern void lua_pushnil(IntPtr L);
    [DllImport("lua51", CallingConvention = CallingConvention.Cdecl)] public static extern void lua_pushnumber(IntPtr L, double n);
    [DllImport("lua51", CallingConvention = CallingConvention.Cdecl)] public static extern void lua_pushboolean(IntPtr L, int b);
    [DllImport("lua51", CallingConvention = CallingConvention.Cdecl)] public static extern int lua_toboolean(IntPtr L, int idx);

    public static byte[]? LerBytes(IntPtr L, int idx)
    {
        if (lua_type(L, idx) == TipoNil) return null;
        var p = lua_tolstring(L, idx, out var tam);
        if (p == IntPtr.Zero) return null;
        var bytes = new byte[(int)tam];
        Marshal.Copy(p, bytes, 0, (int)tam);
        return bytes;
    }

    public static string? LerTexto(IntPtr L, int idx)
    {
        var b = LerBytes(L, idx);
        return b is null ? null : Encoding.UTF8.GetString(b);
    }

    public static void EmpilharBytes(IntPtr L, ReadOnlySpan<byte> dados)
    {
        fixed (byte* p = dados) lua_pushlstring(L, p, (nuint)dados.Length);
    }

    public static void EmpilharTexto(IntPtr L, string texto) => EmpilharBytes(L, Encoding.UTF8.GetBytes(texto));

    public static void DefinirGlobal(IntPtr L, string nome, string valor)
    {
        EmpilharTexto(L, valor);
        lua_setfield(L, GlobalsIndex, nome);
    }

    public static void RegistrarFuncao(IntPtr L, string nome, delegate* unmanaged[Cdecl]<IntPtr, int> fn)
    {
        lua_pushcclosure(L, fn, 0);
        lua_setfield(L, GlobalsIndex, nome);
    }

    // Executa um arquivo Lua. Lança exceção com a mensagem de erro do Lua se falhar.
    public static void ExecutarArquivo(IntPtr L, string caminho)
    {
        var codigo = File.ReadAllBytes(caminho);
        fixed (byte* p = codigo)
        {
            if (luaL_loadbuffer(L, p, (nuint)codigo.Length, "@" + caminho) != 0 || lua_pcall(L, 0, 0, 0) != 0)
            {
                var erro = LerTexto(L, -1) ?? "erro desconhecido";
                lua_settop(L, 0);
                throw new InvalidOperationException(erro);
            }
        }
    }

    // Chama uma função global que recebe um texto e devolve um texto.
    public static string ChamarTexto(IntPtr L, string funcao, string argumento)
    {
        lua_getfield(L, GlobalsIndex, funcao);
        EmpilharTexto(L, argumento);
        if (lua_pcall(L, 1, 1, 0) != 0)
        {
            var erro = LerTexto(L, -1) ?? "erro desconhecido";
            lua_settop(L, 0);
            throw new InvalidOperationException(erro);
        }
        var resultado = LerTexto(L, -1) ?? "";
        lua_settop(L, 0);
        return resultado;
    }
}
