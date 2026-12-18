#!/usr/bin/env python3
"""
Verify that every [Outlet] declared in a *.designer.cs can actually hold the object
the sibling .xib instantiates for it.

Background: the managed outlet setter goes through Runtime.GetNSObject<TDeclared>(handle).
Declaring a BASE type is fine (an upcast). Declaring a type MORE DERIVED than what the
XIB instantiates is an invalid downcast and throws InvalidCastException while the nib
loads -- which is unhandled, so it aborts the process.

Under the old Xamarin registrar this mismatch was tolerated. Microsoft.iOS 26.2's static
registrar enforces it, so latent mismatches became hard crashes on the .NET 10 migration.
See HighlightedTextTrackViewController.AddToButton / AppIconTableViewCell.IconImageView.

Usage:  python3 Tools/CheckIosOutlets/check-ios-outlets.py [project-dir]
Exits 1 and prints every offending outlet if any mismatch is found.
"""

import io
import os
import re
import sys
import glob
import xml.etree.ElementTree as ET

# XIB element tag -> the class UIKit instantiates when no customClass is set.
TAG_DEFAULTS = {
    "view": "UIView", "button": "UIButton", "label": "UILabel",
    "imageView": "UIImageView", "tableView": "UITableView",
    "tableViewCell": "UITableViewCell", "collectionView": "UICollectionView",
    "collectionViewCell": "UICollectionViewCell", "scrollView": "UIScrollView",
    "stackView": "UIStackView", "textField": "UITextField", "textView": "UITextView",
    "searchBar": "UISearchBar", "segmentedControl": "UISegmentedControl",
    "switch": "UISwitch", "slider": "UISlider", "progressView": "UIProgressView",
    "pageControl": "UIPageControl", "activityIndicatorView": "UIActivityIndicatorView",
    "datePicker": "UIDatePicker", "pickerView": "UIPickerView",
    "visualEffectView": "UIVisualEffectView", "toolbar": "UIToolbar",
    "navigationBar": "UINavigationBar", "tabBar": "UITabBar",
    "barButtonItem": "UIBarButtonItem", "constraint": "NSLayoutConstraint",
    "viewController": "UIViewController", "tableViewController": "UITableViewController",
    "navigationController": "UINavigationController", "containerView": "UIView",
    "wkWebView": "WKWebView", "mapView": "MKMapView", "gestureRecognizer": "UIGestureRecognizer",
    "tapGestureRecognizer": "UITapGestureRecognizer", "layoutGuide": "UILayoutGuide",
}

# Minimal UIKit ancestry -- enough to judge the upcasts that actually appear in XIBs.
UIKIT_BASES = {
    "UIButton": "UIControl", "UIControl": "UIView", "UILabel": "UIView",
    "UIImageView": "UIView", "UIScrollView": "UIView", "UITableView": "UIScrollView",
    "UICollectionView": "UIScrollView", "UITextView": "UIScrollView",
    "UIStackView": "UIView", "UITextField": "UIControl", "UISegmentedControl": "UIControl",
    "UISwitch": "UIControl", "UISlider": "UIControl", "UIPageControl": "UIControl",
    "UIDatePicker": "UIControl", "UIProgressView": "UIView", "UISearchBar": "UIView",
    "UIActivityIndicatorView": "UIView", "UIPickerView": "UIView",
    "UIVisualEffectView": "UIView", "UIToolbar": "UIView", "UINavigationBar": "UIView",
    "UITabBar": "UIView", "UITableViewCell": "UIView", "UICollectionViewCell": "UIView",
    "UIView": "UIResponder", "UIResponder": "NSObject", "NSLayoutConstraint": "NSObject",
    "UIBarButtonItem": "NSObject", "UIViewController": "UIResponder",
    "UITableViewController": "UIViewController", "UINavigationController": "UIViewController",
    "UIGestureRecognizer": "NSObject", "UITapGestureRecognizer": "UIGestureRecognizer",
    "WKWebView": "UIView", "MKMapView": "UIView", "UILayoutGuide": "NSObject",
}

# Registered classes that live in referenced binaries rather than this project's sources.
EXTERNAL_CLASSES = {
    "MvxCachedImageView": "UIImageView",   # FFImageLoading.Cross
    "MarqueeLabel": "UILabel",             # lib/MarqueeLabel.dll
}

RX_OUTLET = re.compile(r"\[Outlet\][^\[\]]*?\n\s*([\w\.]+)\s+(\w+)\s*\{\s*get;\s*set;\s*\}", re.M)
RX_CLASS_DECL = re.compile(r"\bclass\s+(\w+)\s*:\s*([\w\.]+)")


def build_bases(project_dir):
    """UIKit ancestry plus every `class X : Y` found in the project's own sources."""
    bases = dict(UIKIT_BASES)
    bases.update(EXTERNAL_CLASSES)
    for path in glob.glob(os.path.join(project_dir, "**", "*.cs"), recursive=True):
        if path.endswith(".designer.cs") or "/obj/" in path or "/bin/" in path:
            continue
        try:
            src = io.open(path, encoding="utf-8-sig").read()
        except (OSError, UnicodeDecodeError):
            continue
        for derived, base in RX_CLASS_DECL.findall(src):
            bases.setdefault(derived, base.split(".")[-1])
    return bases


def is_assignable(actual, declared, bases, seen=None):
    """True if `actual` is `declared` or inherits from it (i.e. the cast is an upcast)."""
    if declared in ("NSObject", "object"):
        return True
    seen = seen or set()
    cur = actual
    while cur and cur not in seen:
        if cur == declared:
            return True
        seen.add(cur)
        cur = bases.get(cur)
    return False


def xib_outlets(xib_path, known):
    """(property -> actual class) for every outlet wired up in this XIB, plus stale customClass names.

    A customClass naming a class that does not exist is not an error here: NSClassFromString
    returns nil and UIKit instantiates the tag's base class instead. We model that, and report
    the dangling name separately as a warning.
    """
    try:
        root = ET.parse(xib_path).getroot()
    except ET.ParseError as exc:
        print("  ! could not parse %s: %s" % (xib_path, exc))
        return {}, []

    by_id = {el.get("id"): el for el in root.iter() if el.get("id")}
    result, stale = {}, []
    for el in root.iter("outlet"):
        prop, dest = el.get("property"), el.get("destination")
        target = by_id.get(dest)
        if prop is None or target is None:
            continue
        fallback = TAG_DEFAULTS.get(target.tag, "NSObject")
        custom = target.get("customClass")
        if custom and custom not in known:
            stale.append((prop, custom, fallback))
            custom = None
        result[prop] = custom or fallback
    return result, stale


def main():
    project_dir = sys.argv[1] if len(sys.argv) > 1 else "BMM.UI.iOS"
    if not os.path.isdir(project_dir):
        print("error: %s is not a directory" % project_dir)
        return 2

    bases = build_bases(project_dir)
    known = set(bases) | set(bases.values()) | set(TAG_DEFAULTS.values())
    problems, warnings, checked = [], [], 0

    for designer in sorted(glob.glob(os.path.join(project_dir, "**", "*.designer.cs"), recursive=True)):
        xib = designer[: -len(".designer.cs")] + ".xib"
        if not os.path.exists(xib):
            continue
        declared = {name: typ for typ, name in RX_OUTLET.findall(io.open(designer, encoding="utf-8-sig").read())}
        actuals, stale = xib_outlets(xib, known)
        for prop, custom, fallback in stale:
            warnings.append((xib, prop, custom, fallback))
        for prop, actual in actuals.items():
            if prop not in declared:
                continue
            checked += 1
            want = declared[prop].split(".")[-1]
            if not is_assignable(actual, want, bases):
                problems.append((designer, prop, want, actual, xib))

    for designer, prop, want, actual, xib in problems:
        print("MISMATCH %s" % designer)
        print("    outlet '%s' is declared as %s," % (prop, want))
        print("    but %s instantiates %s -- an invalid downcast at nib load." % (os.path.basename(xib), actual))

    for xib, prop, custom, fallback in warnings:
        print("WARNING  %s" % xib)
        print("    outlet '%s' targets customClass=\"%s\", which no class implements;" % (prop, custom))
        print("    UIKit will fall back to %s. Harmless today, but the name is dead weight." % fallback)

    print("checked %d outlet(s) across %s" % (checked, project_dir))
    if problems:
        print("FAILED: %d outlet type mismatch(es); these crash the app when the nib loads." % len(problems))
        return 1
    print("OK: every outlet can hold what its XIB instantiates.")
    return 0


if __name__ == "__main__":
    sys.exit(main())
