using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Dockhaven.Models;
using Dockhaven.Services;
using Xunit;
using static Dockhaven.Tests.CaptureMarksTests;

namespace Dockhaven.Tests;

/// <summary>The editor on made-up pictures. No window is shown and nothing of the screen is captured.</summary>
[Collection("UiText")]
public class CaptureEditorTests : IDisposable
{
    private readonly AppLanguage _before = UiText.Current.Language;
    private readonly Sent _sent = new();

    public void Dispose()
    {
        UiText.Current.SetLanguage(_before);
        _sent.Dispose();
    }

    private static BitmapSource Page() => Picture(400, 300, (x, y) => (x + y) % 2 == 0 ? Colors.Black : Colors.White);

    private void With(Action<CaptureEditorWindow> body, Func<bool>? discard = null) => Sta.Run(() =>
    {
        TestApplication.Ensure();
        var editor = new CaptureEditorWindow(Page(), discard ?? (() => true), _sent.To);
        try { body(editor); }
        finally { editor.Close(); Pump(); }
    });

    /// <summary>Runs what was posted to this test's own thread.</summary>
    private static void Pump() => Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.Background);

    private static void Drag(CaptureEditorWindow editor, double x1, double y1, double x2, double y2)
    {
        editor.Press(new Point(x1, y1));
        editor.Drag(new Point(x2, y2));
        editor.Release(new Point(x2, y2));
    }

    private static List<T> All<T>(CaptureEditorWindow editor) where T : DependencyObject =>
        ScreenReader.Walk((DependencyObject)editor.Content).OfType<T>().ToList();

    [Fact]
    public void EveryToolAndButtonIsNamedAndThePictureTakesTheKeyboard() => With(editor =>
    {
        var buttons = All<ButtonBase>(editor);
        Assert.Equal(6, buttons.OfType<RadioButton>().Count());
        Assert.All(buttons, button => Assert.NotEmpty(AutomationProperties.GetName(button)));
        Assert.Equal(buttons.Count, buttons.Select(AutomationProperties.GetName).Distinct().Count());
        Assert.True(editor.Surface.Focusable);
        Assert.NotEmpty(AutomationProperties.GetName(editor.Surface));
        Assert.NotEmpty(AutomationProperties.GetHelpText(editor.Surface));
        Assert.NotNull(System.Windows.Automation.Peers.UIElementAutomationPeer.CreatePeerForElement(editor.Surface));
    });

    [Fact]
    public void TheDigitsChooseATool() => With(editor =>
    {
        foreach (var (key, tool) in new[] { (Key.D2, MarkKind.Text), (Key.D3, MarkKind.Step), (Key.NumPad4, MarkKind.Highlight), (Key.D5, MarkKind.Blur), (Key.D6, MarkKind.Cover), (Key.D1, MarkKind.Arrow) })
        {
            Assert.True(editor.Command(key, ModifierKeys.None));
            Assert.Equal(tool, editor.Tool);
            Assert.Equal(tool, All<RadioButton>(editor).Single(b => b.IsChecked == true).Tag);
        }
        Assert.False(editor.Command(Key.D7, ModifierKeys.None));
    });

    [Fact]
    public void WhatIsShownHasTheBlurInItsPixelsAndUndoTakesItOutAgain() => With(editor =>
    {
        var original = Pixels(editor.Shown!);
        editor.Tool = MarkKind.Blur;
        Drag(editor, 40, 40, 240, 100);
        Assert.Equal(MarkKind.Blur, Assert.Single(editor.Marks.All).Kind);
        var shown = Pixels(editor.Shown!);
        Assert.DoesNotContain(shown.Skip(40).Take(60).SelectMany(r => r.Skip(40).Take(200)), c => c == Colors.Black || c == Colors.White);
        Assert.True(editor.Command(Key.Z, ModifierKeys.Control));
        Assert.Equal(original, Pixels(editor.Shown!));
        Assert.True(editor.Command(Key.Y, ModifierKeys.Control));
        Assert.Equal(shown, Pixels(editor.Shown!));
        editor.Command(Key.Z, ModifierKeys.Control);
        Assert.True(editor.Command(Key.Z, ModifierKeys.Control | ModifierKeys.Shift)); // redo as well
        Assert.Single(editor.Marks.All);
    });

    [Fact]
    public void AClickWithADragToolMakesNoMarkButPlacesAStep() => With(editor =>
    {
        foreach (var tool in new[] { MarkKind.Arrow, MarkKind.Highlight, MarkKind.Blur, MarkKind.Cover })
        {
            editor.Tool = tool;
            Drag(editor, 50, 50, 51, 52);
        }
        Assert.Empty(editor.Marks.All);
        editor.Tool = MarkKind.Step;
        Drag(editor, 50, 50, 50, 50);
        Assert.Equal(new Point(50, 50), Assert.Single(editor.Marks.All).From);
        editor.RemoveAt(new Point(52, 52));
        Assert.Empty(editor.Marks.All);
    });

    [Fact]
    public void TextIsTypedOnThePictureAndArabicRunsRightToLeft() => With(editor =>
    {
        UiText.Current.SetLanguage(AppLanguage.English);
        editor.Tool = MarkKind.Text;
        editor.Press(new Point(200, 50));
        var box = editor.Typing!;
        Assert.NotEmpty(AutomationProperties.GetName(box));
        box.Text = "احفظ هنا";
        Assert.Equal(FlowDirection.RightToLeft, box.FlowDirection);
        Assert.Equal(400 - 200, Canvas.GetRight(box));
        box.Text = "Save";
        Assert.Equal(FlowDirection.LeftToRight, box.FlowDirection);
        Assert.Equal(200, Canvas.GetLeft(box));
        Assert.False(editor.Command(Key.D5, ModifierKeys.None)); // a digit is typed, it chooses nothing
        Assert.False(editor.Command(Key.Z, ModifierKeys.Control)); // the box undoes its own typing
        Assert.True(editor.Command(Key.Enter, ModifierKeys.None));
        Assert.Null(editor.Typing);
        Assert.Equal("Save", Assert.Single(editor.Marks.All).Text);

        editor.Press(new Point(20, 20));
        editor.Typing!.Text = "gone";
        Assert.True(editor.Command(Key.Escape, ModifierKeys.None));
        editor.Press(new Point(20, 20));
        editor.Typing!.Text = "   ";
        editor.CommitText();
        Assert.Single(editor.Marks.All);
    });

    [Fact]
    public void TextStillBeingTypedIsKeptWhenAnotherToolOrPlaceIsChosen() => With(editor =>
    {
        editor.Tool = MarkKind.Text;
        editor.Press(new Point(20, 20));
        editor.Typing!.Text = "one";
        editor.Press(new Point(20, 90));
        editor.Typing!.Text = "two";
        editor.Tool = MarkKind.Arrow;
        Assert.Equal(["one", "two"], editor.Marks.All.Select(m => m.Text));
    });

    [Fact]
    public void TheKeyboardAloneDrawsAndRemovesAMark() => With(editor =>
    {
        editor.Tool = MarkKind.Blur;
        Assert.True(editor.OnPicture(Key.Enter, ModifierKeys.None));      // start in the middle
        for (var i = 0; i < 4; i++) editor.OnPicture(Key.Right, ModifierKeys.Control);
        for (var i = 0; i < 4; i++) editor.OnPicture(Key.Down, ModifierKeys.None);
        editor.OnPicture(Key.Right, ModifierKeys.Shift);
        Assert.True(editor.OnPicture(Key.Space, ModifierKeys.None));
        var mark = Assert.Single(editor.Marks.All);
        Assert.Equal((new Point(200, 150), new Point(200 + 4 * 48 + 1, 150 + 4 * 8)), (mark.From, mark.To));
        editor.OnPicture(Key.Up, ModifierKeys.None);
        editor.OnPicture(Key.Left, ModifierKeys.None);
        Assert.True(editor.OnPicture(Key.Delete, ModifierKeys.None));
        Assert.Empty(editor.Marks.All);
        for (var i = 0; i < 99; i++) editor.OnPicture(Key.Left, ModifierKeys.Control);
        for (var i = 0; i < 99; i++) editor.OnPicture(Key.Up, ModifierKeys.Control);
        editor.Tool = MarkKind.Step;
        editor.OnPicture(Key.Enter, ModifierKeys.None);
        Assert.Equal(new Point(0, 0), editor.Marks.All.Single().From); // the cursor stays on the picture
    });

    [Fact]
    public void EscGivesUpTheDragBeforeItClosesAnything()
    {
        var asked = 0;
        With(editor =>
        {
            editor.Tool = MarkKind.Arrow;
            Drag(editor, 10, 10, 100, 100);
            editor.Press(new Point(5, 5));
            editor.Drag(new Point(90, 20));
            Assert.True(editor.Command(Key.Escape, ModifierKeys.None));
            editor.Release(new Point(90, 20));
            Assert.Single(editor.Marks.All);
            Assert.Equal(0, asked);
        }, () => { asked++; return true; });
        Assert.Equal(1, asked); // the closing at the end of the test
    }

    [Fact]
    public void ClosingWithMarksAsksAndNoKeepsEverything()
    {
        var (asked, answer) = (0, false);
        With(editor =>
        {
            var closed = false;
            editor.Closed += (_, _) => closed = true;
            editor.Tool = MarkKind.Step;
            editor.Press(new Point(9, 9));
            editor.Close();
            Pump();
            Assert.Equal((1, false), (asked, closed));
            Assert.Single(editor.Marks.All);
            Assert.NotNull(editor.Shown);
            answer = true;
            editor.Command(Key.Escape, ModifierKeys.None);
            Pump();
            Assert.Equal((2, true), (asked, closed));
            Assert.Null(editor.Shown); // the pictures are let go
            Assert.Empty(editor.Marks.All);
        }, () => { asked++; return answer; });
    }

    [Fact]
    public void AnUnmarkedCaptureClosesWithoutAQuestion()
    {
        var asked = 0;
        With(editor =>
        {
            var closed = false;
            editor.Closed += (_, _) => closed = true;
            editor.Close();
            Assert.True(closed);
        }, () => { asked++; return true; });
        Assert.Equal(0, asked);
    }

    [Fact]
    public void ThePictureIsNotMirroredInArabic()
    {
        UiText.Current.SetLanguage(AppLanguage.Arabic);
        With(editor =>
        {
            Assert.Equal(FlowDirection.RightToLeft, editor.FlowDirection);
            Assert.Equal(FlowDirection.LeftToRight, editor.Surface.FlowDirection);
        });
    }

    [Theory]
    [InlineData("Cover", Key.Right)]
    [InlineData("Cover", Key.Down)]
    [InlineData("Blur", Key.Right)]
    public void ACoverOrBlurWithoutAreaIsNotAddedOrAnnouncedAsAdded(string kind, Key along) => With(editor =>
    {
        editor.Tool = Enum.Parse<MarkKind>(kind);
        editor.OnPicture(Key.Enter, ModifierKeys.None);
        editor.OnPicture(along, ModifierKeys.Control); // one direction only
        editor.OnPicture(Key.Enter, ModifierKeys.None);
        Assert.Empty(editor.Marks.All);
        Assert.Equal(UiText.Get("CaptureNoArea"), editor.Status);
    });

    // ---- copy, save and pin ----

    private static void Hide(CaptureEditorWindow editor)
    {
        editor.Tool = MarkKind.Cover;
        Drag(editor, 40, 40, 240, 100);
    }

    private static Color At(Color[][] pixels) => pixels[60][100];

    private static readonly Color Dark = Color.FromRgb(30, 28, 28);

    [Fact]
    public void CopySaveAndPinGiveTheCoveredPictureAndNothingElse() => With(editor =>
    {
        Hide(editor);
        foreach (var key in new[] { Key.C, Key.S, Key.P }) Assert.True(editor.Command(key, ModifierKeys.Control));
        var copied = Assert.Single(_sent.Copied);
        Assert.Equal(Dark, At(copied));
        Assert.Equal(copied, _sent.Saved());
        Assert.Equal(copied, Assert.Single(_sent.Pinned));
        Assert.Equal(copied, Pixels(editor.Shown!));
    });

    [Fact]
    public void TheButtonsDoTheSameAsTheKeys() => With(editor =>
    {
        foreach (var name in new[] { "CaptureCopy", "CaptureSave", "CapturePin" })
            All<Button>(editor).Single(b => AutomationProperties.GetName(b) == UiText.Get(name)).RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        Assert.Single(_sent.Copied);
        Assert.Single(_sent.Files);
        Assert.Single(_sent.Pinned);
    });

    [Fact]
    public void TextStillBeingTypedIsInWhatIsSaved() => With(editor =>
    {
        editor.Tool = MarkKind.Text;
        editor.Press(new Point(20, 20));
        editor.Typing!.Text = "note";
        Assert.False(editor.Command(Key.C, ModifierKeys.Control)); // the box copies its own text
        Assert.True(editor.Command(Key.S, ModifierKeys.Control));
        Assert.Null(editor.Typing);
        Assert.Equal("note", Assert.Single(editor.Marks.All).Text);
        Assert.Equal(Pixels(editor.Shown!), _sent.Saved());
    });

    [Fact]
    public void AfterSavingNoUndoBringsBackWhatWasCovered() => With(editor =>
    {
        editor.Tool = MarkKind.Arrow;
        Drag(editor, 10, 200, 300, 200);
        Hide(editor);
        editor.Command(Key.S, ModifierKeys.Control);
        for (var i = 0; i < 5; i++) editor.Command(Key.Z, ModifierKeys.Control);
        Assert.Empty(editor.Marks.All);
        Assert.Equal(Dark, At(Pixels(editor.Shown!)));
    });

    [Fact]
    public void SavingAgainAfterALaterCoverLeavesNoUncoveredFile() => With(editor =>
    {
        editor.Command(Key.S, ModifierKeys.Control);
        Assert.NotEqual(Dark, At(_sent.Saved()));
        Hide(editor);
        editor.Command(Key.S, ModifierKeys.Control);
        Assert.Equal(Dark, At(_sent.Saved())); // the one file, replaced
    });

    [Fact]
    public void ARedactionThatCannotBeMadePermanentWritesNothing() => With(editor =>
    {
        Hide(editor);
        editor.Render = (_, _) => throw new OutOfMemoryException();
        Assert.True(editor.Command(Key.S, ModifierKeys.Control));
        Assert.Empty(_sent.Files);
        Assert.Equal(UiText.Get("CaptureSaveFailed"), editor.Status);
        Assert.Equal(MarkKind.Cover, Assert.Single(editor.Marks.All).Kind);
        editor.Render = CaptureMarks.Render;
        Assert.True(editor.Command(Key.S, ModifierKeys.Control));
        Assert.Equal(Dark, At(_sent.Saved()));
        Assert.Empty(editor.Marks.All); // now it is permanent
    });

    [Fact]
    public void ASaveThatFailsKeepsEveryStepAndStillAsks()
    {
        var asked = 0;
        With(editor =>
        {
            File.WriteAllText(Path.Combine(_sent.Folder, "file"), "");
            _sent.Folder = Path.Combine(_sent.Folder, "file", "folder"); // a folder cannot be made inside a file
            Hide(editor);
            editor.Command(Key.S, ModifierKeys.Control);
            editor.Close();
            Pump();
            Assert.Equal(1, asked);
            Assert.True(editor.Command(Key.Z, ModifierKeys.Control));
            Assert.Empty(editor.Marks.All);
        }, () => { asked++; return false; });
    }

    [Theory]
    [InlineData(Key.C)]
    [InlineData(Key.S)]
    [InlineData(Key.P)]
    public void ClosingAsksNoMoreUntilTheMarksChangeAgain(Key keep)
    {
        var asked = 0;
        With(editor =>
        {
            var closed = false;
            editor.Closed += (_, _) => closed = true;
            editor.Tool = MarkKind.Step;
            editor.Press(new Point(9, 9));
            editor.Command(keep, ModifierKeys.Control);
            editor.Press(new Point(90, 90));
            editor.Close();
            Pump();
            Assert.Equal((1, false), (asked, closed));
            editor.Command(Key.Z, ModifierKeys.Control); // back to what was kept
            editor.Close();
            Assert.True(closed);
            Assert.Equal(1, asked);
        }, () => { asked++; return false; });
    }

    [Fact]
    public void ClosingAsksWhileTheSavedFileShowsWhatHasBeenCoveredSince()
    {
        var asked = 0;
        With(editor =>
        {
            editor.Command(Key.S, ModifierKeys.Control);
            Hide(editor);
            editor.Command(Key.C, ModifierKeys.Control); // copied, but the file is as it was
            Assert.True(editor.SavedShowsMore);
            editor.Close();
            Pump();
            Assert.Equal(1, asked);
            editor.Command(Key.S, ModifierKeys.Control);
            Assert.False(editor.SavedShowsMore);
        }, () => { asked++; return false; });
        Assert.Equal(1, asked);
    }

    [Fact]
    public void ABusyClipboardOrTooManyPinsKeepsNothing()
    {
        var asked = 0;
        With(editor =>
        {
            (_sent.ClipboardBusy, _sent.PinsFull) = (true, true);
            Hide(editor);
            editor.Command(Key.C, ModifierKeys.Control);
            editor.Command(Key.P, ModifierKeys.Control);
            editor.Close();
            Pump();
            Assert.Equal(1, asked);
        }, () => { asked++; return true; });
    }

    [Fact]
    public void AScrollingCaptureOpensInAScrollableEditor()
    {
        Sta.Run(() =>
        {
            TestApplication.Ensure();
            var page = Picture(160, 2200, (_, _) => Colors.White);
            var editor = new CaptureEditorWindow(page, () => true, _sent.To, scrolling: true);
            try
            {
                var viewport = Assert.IsType<ScrollViewer>(editor.Surface.Content);
                Assert.Equal(ScrollBarVisibility.Auto, viewport.VerticalScrollBarVisibility);
                Assert.Equal(2200, editor.Shown!.PixelHeight);
                var root = (FrameworkElement)editor.Content;
                var visible = new Rect(0, 0, 880, 520);
                root.Measure(visible.Size);
                root.Arrange(visible);
                root.UpdateLayout();
                Assert.True(viewport.ScrollableHeight > 0,
                    $"root {root.ActualWidth} × {root.ActualHeight}, viewport {viewport.ActualWidth} × {viewport.ActualHeight}, extent {viewport.ExtentHeight}, visible {viewport.ViewportHeight}");
                Assert.True(editor.OnPicture(Key.PageDown, ModifierKeys.None));
                Pump();
                root.UpdateLayout();
                Assert.True(viewport.VerticalOffset > 0);

                editor.Tool = MarkKind.Step;
                var top = viewport.VerticalOffset * 2200 / viewport.ExtentHeight;
                var bottom = (viewport.VerticalOffset + viewport.ViewportHeight) * 2200 / viewport.ExtentHeight;
                Assert.True(editor.OnPicture(Key.Enter, ModifierKeys.None));
                Assert.InRange(Assert.Single(editor.Marks.All).From.Y, top, bottom);
            }
            finally { editor.Close(); }
        });
    }

    // ---- nothing leaves that was not meant ----

    [Theory]
    [InlineData(Key.C)]
    [InlineData(Key.S)]
    [InlineData(Key.P)]
    public void NothingLeavesWhileAMarkIsStillBeingMade(Key key) => With(editor =>
    {
        editor.Tool = MarkKind.Cover;
        Assert.True(editor.OnPicture(Key.Enter, ModifierKeys.None));   // the keyboard's cover, not ended yet
        editor.OnPicture(Key.Right, ModifierKeys.Control);
        editor.OnPicture(Key.Down, ModifierKeys.Control);
        editor.Command(key, ModifierKeys.Control);
        Assert.Equal((0, 0, 0), (_sent.Copied.Count, _sent.Files.Length, _sent.Pinned.Count));
        Assert.Equal(UiText.Get("CaptureFinishMark"), editor.Status);
        Assert.True(editor.OnPicture(Key.Enter, ModifierKeys.None));   // still there to be ended
        editor.Command(key, ModifierKeys.Control);
        Assert.Equal(1, _sent.Copied.Count + _sent.Files.Length + _sent.Pinned.Count);

        editor.Press(new Point(10, 10));                              // the mouse's, while it is held
        editor.Drag(new Point(90, 90));
        editor.Command(Key.C, ModifierKeys.Control);
        Assert.Equal(key == Key.C ? 1 : 0, _sent.Copied.Count);
    });

    [Theory]
    [InlineData(Key.C)]
    [InlineData(Key.S)]
    [InlineData(Key.P)]
    public void NothingLeavesWhenTheMarksCouldNotBeDrawn(Key key) => With(editor =>
    {
        editor.Render = (_, _) => throw new OutOfMemoryException();
        Record.Exception(() => Hide(editor));
        editor.Command(key, ModifierKeys.Control);
        Assert.Equal((0, 0, 0), (_sent.Copied.Count, _sent.Files.Length, _sent.Pinned.Count));
        Assert.Equal(UiText.Get("CaptureRenderFailed"), editor.Status);
        editor.Render = CaptureMarks.Render;
        editor.Command(Key.Z, ModifierKeys.Control);
        editor.Command(key, ModifierKeys.Control);
        Assert.Equal(1, _sent.Copied.Count + _sent.Files.Length + _sent.Pinned.Count);
    });

    [Fact]
    public void ClosingAsksWhenASavedMarkHasBeenTakenOff()
    {
        var asked = 0;
        With(editor =>
        {
            editor.Tool = MarkKind.Step;
            editor.Press(new Point(90, 90));
            editor.Command(Key.S, ModifierKeys.Control);
            editor.RemoveAt(new Point(90, 90));
            Assert.Empty(editor.Marks.All);
            editor.Close();
            Pump();
            Assert.Equal(1, asked);
        }, () => { asked++; return false; });
    }

    [Fact]
    public void TheWindowSwitcherKeepsNoPictureOfAnEditor() => Sta.Run(() =>
    {
        TestApplication.Ensure();
        var editor = new CaptureEditorWindow(Page(), () => true, _sent.To);
        nint handle = 0;
        try
        {
            handle = new System.Windows.Interop.WindowInteropHelper(editor).EnsureHandle();
            Assert.False(AltTabSwitcher.MayPicture(handle));
        }
        finally { editor.Close(); Pump(); }
        Assert.True(AltTabSwitcher.MayPicture(handle)); // the number may go to another window
    });

    // ---- how it is started ----

    [Theory]
    [InlineData("capturearea")]
    [InlineData("capturewindow")]
    [InlineData("capturescreen")]
    [InlineData("capturescrolling")]
    public void EveryCaptureHasAShortcutRowThatTakesNoKeyByItself(string id) => Assert.Null(ShortcutActions.ById(id)!.Default);

    [Theory]
    [InlineData(AppLanguage.English, "screenshot", SystemCommandId.CaptureArea)]
    [InlineData(AppLanguage.English, "capture window", SystemCommandId.CaptureWindow)]
    [InlineData(AppLanguage.English, "full screen screenshot", SystemCommandId.CaptureScreen)]
    [InlineData(AppLanguage.Turkish, "ekran görüntüsü", SystemCommandId.CaptureArea)]
    [InlineData(AppLanguage.Arabic, "التقاط نافذة", SystemCommandId.CaptureWindow)]
    [InlineData(AppLanguage.English, "scrolling capture", SystemCommandId.CaptureScrolling)]
    [InlineData(AppLanguage.Turkish, "kaydırarak yakala", SystemCommandId.CaptureScrolling)]
    [InlineData(AppLanguage.Arabic, "التقاط بالتمرير", SystemCommandId.CaptureScrolling)]
    [InlineData(AppLanguage.English, "unpin", SystemCommandId.ClosePins)]
    [InlineData(AppLanguage.Turkish, "sabitlenen görüntüleri kapat", SystemCommandId.ClosePins)]
    [InlineData(AppLanguage.Arabic, "إغلاق اللقطات المثبتة", SystemCommandId.ClosePins)]
    public void QuickSearchFindsTheCaptureCommands(AppLanguage language, string query, SystemCommandId expected)
    {
        UiText.Current.SetLanguage(language);
        var compare = CultureInfo.GetCultureInfo(UiText.ContentLanguage.IetfLanguageTag).CompareInfo;
        var hit = WindowsCommands.Find(query, compare, WindowsCommands.Available(true)).OrderBy(m => m.Rank).First();
        Assert.Equal(expected, hit.Command.Id);
        Assert.False(hit.Command.NeedsConfirmation);
    }
}
