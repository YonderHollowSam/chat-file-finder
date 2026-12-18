// SPDX-License-Identifier: MPL-2.0
using System;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Linq;
using WatchDesktop;
using Watch;

namespace CodexLaunch;

internal static class LanguagePack
{
    static string? Preference=>UpdateCatalog.DataRoot is {} folder?
        Path.Combine(folder,"ChatFileFinder","language.txt"):null;
    internal static void ReadPreference(string? isolatedPath=null)
    {
        try {
            var file=isolatedPath??Preference;
            Ui.English=LocalPreferences.Read(file)=="en";
        } catch {Ui.English=false;}
    }
    public static void Load(bool user)
    {
        if(user)ReadPreference();
        Apply(Ui.English,false);
    }
    public static bool Apply(bool english,bool persist,string? isolatedPath=null)
    {
        Ui.English=english;
        foreach(var label in Ui.Strings)
            Application.Current.Resources[label.Key]=english?label.Value:label.Key;
        // DataGridColumn isn't in the visual tree, so it can retain a resolved
        // resource after a switch, including in tabs that aren't currently visible.
        foreach(Window window in Application.Current.Windows)
        {
            if(window is UsageWindow usage)usage.Relabel();
            if(window is Details d)d.Relabel();
            if(window is ChatPicker picker)picker.Relabel();
        }
        if(!persist)return true;
        try{
            if((isolatedPath??Preference) is not {} path)return false;
            LocalPreferences.Save(path,english?"en":"zh-CN");
            return true;
        } catch{return false;}
    }
    public static void Columns(params DataGrid[] tables)
    {
        foreach(var column in tables.SelectMany(t=>t.Columns))
            if(column.Header is string text)column.Header=Ui.Reword(text);
    }
}
