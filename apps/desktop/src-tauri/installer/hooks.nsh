; Flick installer hooks. installer.nsi includes this file near its top, before ${BUNDLEID},
; ${PRODUCTNAME} and the template's variables exist, so everything here is a macro: it expands
; where the template inserts it.
;
; Capture folder: where Snip saves screenshots and recordings. The choice is written to
; HKCU "Software\${BUNDLEID}" "CaptureFolder"; the app imports it once while its own
; `[features.snip] folder` is empty, then its config wins.

!include LogicLib.nsh
!include nsDialogs.nsh

; Inserted by installer.nsi right after the install-directory page, so $INSTDIR is final.
!macro FLICK_CAPTURE_FOLDER_PAGE
  Var CaptureFolder
  Var CaptureFolderInput

  Page custom CaptureFolderPage CaptureFolderLeave

  Function CaptureFolderPage
    ; Updates, passive and silent installs keep the earlier choice, or the app's default.
    ${If} $PassiveMode = 1
    ${OrIf} $UpdateMode = 1
      Abort
    ${EndIf}
    ReadRegStr $0 HKCU "Software\${BUNDLEID}" "CaptureFolder"
    ${If} $0 != ""
      Abort
    ${EndIf}
    ${If} $CaptureFolder == ""
      StrCpy $CaptureFolder "$PICTURES\${PRODUCTNAME}"
    ${EndIf}

    !insertmacro MUI_HEADER_TEXT "Capture folder" "Choose where ${PRODUCTNAME} saves screenshots and recordings."
    nsDialogs::Create 1018
    Pop $0
    ${If} $0 == error
      Abort
    ${EndIf}
    ${NSD_CreateLabel} 0 0 100% 24u "Screenshots and recordings are saved in this folder. You can change it later in ${PRODUCTNAME} Settings."
    Pop $0
    ${NSD_CreateDirRequest} 0 30u 78% 12u "$CaptureFolder"
    Pop $CaptureFolderInput
    ${NSD_CreateBrowseButton} 80% 29u 20% 14u "Browse..."
    Pop $0
    ${NSD_OnClick} $0 CaptureFolderBrowse
    nsDialogs::Show
  FunctionEnd

  Function CaptureFolderBrowse
    Pop $0
    ${NSD_GetText} $CaptureFolderInput $1
    nsDialogs::SelectFolderDialog "Choose the capture folder" "$1"
    Pop $0
    ${If} $0 != error
      ${NSD_SetText} $CaptureFolderInput "$0"
    ${EndIf}
  FunctionEnd

  Function CaptureFolderLeave
    ${NSD_GetText} $CaptureFolderInput $0

    ; Absolute only: a drive path (C:\...) or a UNC path (\\server\share\...).
    StrCpy $1 $0 2 1
    StrCpy $2 $0 2
    ${If} $1 != ":\"
    ${AndIf} $2 != "\\"
      MessageBox MB_ICONEXCLAMATION|MB_OK "Enter a full folder path, such as $PICTURES\${PRODUCTNAME}."
      Abort
    ${EndIf}

    ; Drop one trailing backslash, but keep a drive root such as C:\ whole.
    StrLen $1 $0
    StrCpy $2 $0 1 -1
    ${If} $1 > 3
    ${AndIf} $2 == "\"
      StrCpy $0 $0 -1
    ${EndIf}

    ; Inside the install folder, the folder itself included. StrCmp (==) ignores case.
    ; ponytail: plain prefix test; ".." segments and 8.3 short names are not resolved.
    StrLen $1 "$INSTDIR\"
    StrCpy $2 "$0\" $1
    ${If} $2 == "$INSTDIR\"
      ${If} ${Cmd} `MessageBox MB_ICONEXCLAMATION|MB_YESNO|MB_DEFBUTTON2 "This folder is inside the ${PRODUCTNAME} install folder ($INSTDIR). Uninstalling or reinstalling ${PRODUCTNAME} can delete it, with every screenshot and recording in it.$\r$\n$\r$\nUse this folder anyway?" IDNO`
        Abort
      ${EndIf}
    ${EndIf}

    StrCpy $CaptureFolder $0
  FunctionEnd
!macroend

!macro NSIS_HOOK_POSTINSTALL
  ; Empty when the page was skipped: an existing value stays as it is.
  ${If} $CaptureFolder != ""
    WriteRegStr HKCU "Software\${BUNDLEID}" "CaptureFolder" "$CaptureFolder"
  ${EndIf}
!macroend

!macro NSIS_HOOK_POSTUNINSTALL
  ; Full uninstall only; an update keeps the choice. The folder itself is never touched.
  ${If} $UpdateMode <> 1
    DeleteRegValue HKCU "Software\${BUNDLEID}" "CaptureFolder"
    DeleteRegKey /ifempty HKCU "Software\${BUNDLEID}"
  ${EndIf}
!macroend
