using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace HallaStatsUploader;

/// <summary>The few GTK 3 / GLib / AppIndicator calls the Linux front end needs (no NuGet packages).
/// Only non-variadic functions: C varargs can't be called safely this way.</summary>
static unsafe partial class Gtk
{
    const string GtkLib = "libgtk-3.so.0", GObj = "libgobject-2.0.so.0", GLib = "libglib-2.0.so.0", Gio = "libgio-2.0.so.0";

    [LibraryImport(GtkLib, StringMarshalling = StringMarshalling.Utf8)] public static partial nint gtk_application_new(string id, int flags);
    [LibraryImport(GtkLib)] public static partial nint gtk_application_window_new(nint app);
    [LibraryImport(GtkLib, StringMarshalling = StringMarshalling.Utf8)] public static partial void gtk_window_set_title(nint w, string t);
    [LibraryImport(GtkLib)] public static partial void gtk_window_set_resizable(nint w, int r);
    [LibraryImport(GtkLib)] public static partial void gtk_window_present(nint w);
    [LibraryImport(GtkLib)] public static partial void gtk_window_set_transient_for(nint w, nint parent);
    [LibraryImport(GtkLib)] public static partial void gtk_window_set_modal(nint w, int m);
    [LibraryImport(GtkLib, StringMarshalling = StringMarshalling.Utf8)] public static partial int gtk_window_set_default_icon_from_file(string f, nint err);
    [LibraryImport(GtkLib)] public static partial void gtk_container_add(nint c, nint w);
    [LibraryImport(GtkLib)] public static partial void gtk_container_set_border_width(nint c, uint n);
    [LibraryImport(GtkLib)] public static partial nint gtk_box_new(int vertical, int spacing);
    [LibraryImport(GtkLib)] public static partial void gtk_box_pack_start(nint b, nint w, int expand, int fill, uint pad);
    [LibraryImport(GtkLib)] public static partial nint gtk_separator_new(int orientation);
    [LibraryImport(GtkLib, StringMarshalling = StringMarshalling.Utf8)] public static partial nint gtk_label_new(string? t);
    [LibraryImport(GtkLib, StringMarshalling = StringMarshalling.Utf8)] public static partial void gtk_label_set_text(nint l, string t);
    [LibraryImport(GtkLib, StringMarshalling = StringMarshalling.Utf8)] public static partial void gtk_label_set_markup(nint l, string t);
    [LibraryImport(GtkLib)] public static partial void gtk_label_set_line_wrap(nint l, int w);
    [LibraryImport(GtkLib)] public static partial void gtk_label_set_max_width_chars(nint l, int n);
    [LibraryImport(GtkLib)] public static partial void gtk_label_set_xalign(nint l, float x);
    [LibraryImport(GtkLib)] public static partial nint gtk_entry_new();
    [LibraryImport(GtkLib)] private static partial nint gtk_entry_get_text(nint e);
    [LibraryImport(GtkLib, StringMarshalling = StringMarshalling.Utf8)] public static partial void gtk_entry_set_text(nint e, string t);
    [LibraryImport(GtkLib, StringMarshalling = StringMarshalling.Utf8)] public static partial void gtk_entry_set_placeholder_text(nint e, string t);
    [LibraryImport(GtkLib)] public static partial void gtk_entry_set_visibility(nint e, int v);
    [LibraryImport(GtkLib)] public static partial void gtk_entry_set_width_chars(nint e, int n);
    [LibraryImport(GtkLib, StringMarshalling = StringMarshalling.Utf8)] public static partial nint gtk_button_new_with_label(string t);
    [LibraryImport(GtkLib, StringMarshalling = StringMarshalling.Utf8)] public static partial nint gtk_check_button_new_with_label(string t);
    [LibraryImport(GtkLib)] public static partial int gtk_toggle_button_get_active(nint b);
    [LibraryImport(GtkLib, StringMarshalling = StringMarshalling.Utf8)] public static partial nint gtk_link_button_new_with_label(string uri, string t);
    [LibraryImport(GtkLib)] public static partial void gtk_widget_show_all(nint w);
    [LibraryImport(GtkLib)] public static partial void gtk_widget_hide(nint w);
    [LibraryImport(GtkLib)] public static partial void gtk_widget_destroy(nint w);
    [LibraryImport(GtkLib)] public static partial void gtk_widget_set_sensitive(nint w, int s);
    [LibraryImport(GtkLib)] public static partial void gtk_widget_set_halign(nint w, int a);
    [LibraryImport(GtkLib)] public static partial nint gtk_menu_new();
    [LibraryImport(GtkLib)] public static partial void gtk_menu_shell_append(nint m, nint i);
    [LibraryImport(GtkLib, StringMarshalling = StringMarshalling.Utf8)] public static partial nint gtk_menu_item_new_with_label(string t);
    [LibraryImport(GtkLib, StringMarshalling = StringMarshalling.Utf8)] public static partial void gtk_menu_item_set_label(nint i, string t);
    [LibraryImport(GtkLib, StringMarshalling = StringMarshalling.Utf8)] public static partial nint gtk_check_menu_item_new_with_label(string t);
    [LibraryImport(GtkLib)] public static partial int gtk_check_menu_item_get_active(nint i);
    [LibraryImport(GtkLib)] public static partial void gtk_check_menu_item_set_active(nint i, int a);
    [LibraryImport(GtkLib)] public static partial nint gtk_separator_menu_item_new();
    [LibraryImport(GtkLib)] public static partial nint gtk_dialog_new();
    [LibraryImport(GtkLib, StringMarshalling = StringMarshalling.Utf8)] public static partial nint gtk_dialog_add_button(nint d, string t, int response);
    [LibraryImport(GtkLib)] public static partial nint gtk_dialog_get_content_area(nint d);
    [LibraryImport(GtkLib)] public static partial int gtk_dialog_run(nint d);
    [LibraryImport(GtkLib, StringMarshalling = StringMarshalling.Utf8)] public static partial nint gtk_file_chooser_native_new(string title, nint parent, int action, string? accept, string? cancel);
    [LibraryImport(GtkLib)] public static partial int gtk_native_dialog_run(nint d);
    [LibraryImport(GtkLib)] private static partial nint gtk_file_chooser_get_filename(nint d);
    [LibraryImport(GtkLib, StringMarshalling = StringMarshalling.Utf8)] public static partial int gtk_file_chooser_set_current_folder(nint d, string f);
    [LibraryImport(GtkLib)] public static partial void gtk_file_chooser_set_show_hidden(nint d, int s);

    [LibraryImport(Gio)] public static partial int g_application_run(nint app, int argc, nint argv);
    [LibraryImport(Gio)] public static partial void g_application_hold(nint app);
    [LibraryImport(Gio)] public static partial void g_application_quit(nint app);
    [LibraryImport(Gio, StringMarshalling = StringMarshalling.Utf8)] public static partial void g_application_send_notification(nint app, string? id, nint n);
    [LibraryImport(Gio, StringMarshalling = StringMarshalling.Utf8)] public static partial nint g_notification_new(string title);
    [LibraryImport(Gio, StringMarshalling = StringMarshalling.Utf8)] public static partial void g_notification_set_body(nint n, string body);
    [LibraryImport(GObj)] public static partial void g_object_unref(nint o);
    [LibraryImport(GObj, StringMarshalling = StringMarshalling.Utf8)] private static partial ulong g_signal_connect_data(nint o, string signal, nint handler, nint data, nint destroy, int flags);
    [LibraryImport(GLib)] private static partial uint g_idle_add(nint f, nint data);
    [LibraryImport(GLib)] private static partial void g_free(nint p);

    // ---- callbacks: the managed delegate travels as a GCHandle in the user-data pointer
    /// <summary>For signals shaped (object, data): clicked, activate, changed, toggled, startup.</summary>
    public static void On(nint o, string signal, Action a) =>
        g_signal_connect_data(o, signal, (nint)(delegate* unmanaged[Cdecl]<nint, nint, void>)&Plain, Handle(a), 0, 0);

    /// <summary>delete-event: runs the action and keeps the window alive.</summary>
    public static void OnClose(nint window, Action a) =>
        g_signal_connect_data(window, "delete-event", (nint)(delegate* unmanaged[Cdecl]<nint, nint, nint, int>)&Delete, Handle(a), 0, 0);

    /// <summary>Runs the action on the GTK thread; callable from any thread.</summary>
    public static void OnUi(Action a) => g_idle_add((nint)(delegate* unmanaged[Cdecl]<nint, int>)&Idle, Handle(a));

    static nint Handle(Action a) => GCHandle.ToIntPtr(GCHandle.Alloc(a));

    static void Run(nint data)
    {
        // an exception must never unwind into C
        try { ((Action)GCHandle.FromIntPtr(data).Target!)(); } catch (Exception e) { Log.Write($"UI error: {e.Message}"); }
    }
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])] static void Plain(nint o, nint data) => Run(data);
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])] static int Delete(nint o, nint ev, nint data) { Run(data); return 1; }
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])] static int Idle(nint data) { Run(data); GCHandle.FromIntPtr(data).Free(); return 0; }

    // ---- small helpers
    public static string EntryText(nint e) => Marshal.PtrToStringUTF8(gtk_entry_get_text(e)) ?? "";

    public static string? PickFolder(nint parent, string title, string current)
    {
        var d = gtk_file_chooser_native_new(title, parent, 2 /* select folder */, "Select", "Cancel");
        gtk_file_chooser_set_show_hidden(d, 1); // the Proton prefix is inside ~/.local
        if (Directory.Exists(current)) gtk_file_chooser_set_current_folder(d, current);
        string? path = null;
        if (gtk_native_dialog_run(d) == -3 /* accept */)
        {
            var p = gtk_file_chooser_get_filename(d);
            path = Marshal.PtrToStringUTF8(p);
            g_free(p);
        }
        g_object_unref(d);
        return path;
    }

    // ---- tray icon: an optional library, loaded only if the system has it
    /// <summary>Adds a tray icon with this menu. False when the system has no AppIndicator library.</summary>
    public static bool AddTray(string iconPath, nint menu)
    {
        if (!NativeLibrary.TryLoad("libayatana-appindicator3.so.1", out var lib) && !NativeLibrary.TryLoad("libappindicator3.so.1", out lib)) return false;
        if (!NativeLibrary.TryGetExport(lib, "app_indicator_new", out var create) || !NativeLibrary.TryGetExport(lib, "app_indicator_set_status", out var status)
            || !NativeLibrary.TryGetExport(lib, "app_indicator_set_menu", out var setMenu) || !NativeLibrary.TryGetExport(lib, "app_indicator_set_title", out var setTitle)) return false;
        nint id = Marshal.StringToCoTaskMemUTF8("hallastats-uploader"), icon = Marshal.StringToCoTaskMemUTF8(iconPath), title = Marshal.StringToCoTaskMemUTF8("HallaStats Replay Uploader");
        var ind = ((delegate* unmanaged[Cdecl]<nint, nint, int, nint>)create)(id, icon, 0);
        ((delegate* unmanaged[Cdecl]<nint, nint, void>)setTitle)(ind, title);
        ((delegate* unmanaged[Cdecl]<nint, nint, void>)setMenu)(ind, menu);
        ((delegate* unmanaged[Cdecl]<nint, int, void>)status)(ind, 1 /* active */);
        Marshal.FreeCoTaskMem(id); Marshal.FreeCoTaskMem(icon); Marshal.FreeCoTaskMem(title);
        return true;
    }
}
