using System;
using System.Runtime.InteropServices;

using Windows.Win32.Foundation;
using Windows.Win32.System.Com.StructuredStorage;
using Windows.Win32.System.Variant;
using Windows.Win32.UI.Shell.PropertiesSystem;

using WinQuickLook.Extensions;

using Xunit;

namespace WinQuickLook.Tests.Extensions;

public unsafe class PropertyStoreExtensionsTests
{
    [Fact]
    public void GetString_NumericVariant_DoesNotDereferenceNumericValue()
    {
        var value = default(PROPVARIANT);
        value.Anonymous.Anonymous.vt = VARENUM.VT_UI4;
        value.Anonymous.Anonymous.Anonymous.ulVal = 1;
        var store = new PropertyStoreStub(value);

        Assert.Null(store.GetString(default));
    }

    [Fact]
    public void GetString_StringVariant_ReturnsText()
    {
        var value = CreateString("日本語のタイトル");
        var store = new PropertyStoreStub(value);

        Assert.Equal("日本語のタイトル", store.GetString(default));
    }

    [Fact]
    public void GetStringArray_SingleString_DoesNotInterpretPointerAsVector()
    {
        var value = CreateString("artist");
        var store = new PropertyStoreStub(value);

        Assert.Empty(store.GetStringArray(default));
    }

    [Fact]
    public void GetStringArray_Vector_ReturnsAllStrings()
    {
        var pointers = Marshal.AllocCoTaskMem(2 * IntPtr.Size);
        Marshal.WriteIntPtr(pointers, Marshal.StringToCoTaskMemUni("first"));
        Marshal.WriteIntPtr(pointers, IntPtr.Size, Marshal.StringToCoTaskMemUni("second"));
        var value = default(PROPVARIANT);
        value.Anonymous.Anonymous.vt = VARENUM.VT_VECTOR | VARENUM.VT_LPWSTR;
        value.Anonymous.Anonymous.Anonymous.calpwstr = new CALPWSTR { cElems = 2, pElems = (PWSTR*)pointers };
        var store = new PropertyStoreStub(value);

        Assert.Equal(new[] { "first", "second" }, store.GetStringArray(default));
    }

    [Fact]
    public void GetString_Failure_DoesNotReadReturnedValue()
    {
        var value = CreateString("unavailable");
        var store = new PropertyStoreStub(value, new HRESULT(unchecked((int)0x80004005)));

        Assert.Null(store.GetString(default));
    }

    private static PROPVARIANT CreateString(string text)
    {
        var value = default(PROPVARIANT);
        value.Anonymous.Anonymous.vt = VARENUM.VT_LPWSTR;
        value.Anonymous.Anonymous.Anonymous.pwszVal = new PWSTR((char*)Marshal.StringToCoTaskMemUni(text));

        return value;
    }

    private sealed class PropertyStoreStub(PROPVARIANT value, HRESULT result = default) : IPropertyStore
    {
        public HRESULT GetValue(PROPERTYKEY* key, out PROPVARIANT pv)
        {
            pv = value;

            return result;
        }

        public HRESULT GetCount(out uint count) => throw new NotSupportedException();
        public HRESULT GetAt(uint index, PROPERTYKEY* key) => throw new NotSupportedException();
        public HRESULT SetValue(PROPERTYKEY* key, in PROPVARIANT pv) => throw new NotSupportedException();
        public HRESULT Commit() => throw new NotSupportedException();
    }
}
